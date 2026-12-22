using System;
using System.IO;
using System.Linq;
using Clipper2Lib;
using ProjectCounty.Foundation;
using UnityEditor;
using UnityEngine;
using Town=ProjectCounty.Foundation.TownSimulation.Town;

public static class CityRoadCheck
{
    [MenuItem("Project County/Verify Automatic City Streets")]
    public static void Verify()
    {
        var map=new TerrainMap(manualRoadsOnly:true);
        var center=map.Jurisdictions.Find("rosewood").Label;
        MapPoint At(double x)=>new(center.X+x,center.Z);
        map.BeginStroke();map.Dab(center,1350,1,7,BrushMode.Flatten,125);map.EndStroke();
        using var session=new TerrainSession(map);
        session.SetRuralEnabled(false);
        Require(session.BuildRoad(RoadRequest.Between(At(-400),At(400),null,type:RoadType.LocalStreet))&&
            session.PlaceTown(center),"Could not establish Rosewood on the test street.");
        var town=map.Towns.Towns[1];
        Require(!town.Automatic&&town.Homes.Count==3&&town.Roads.SequenceEqual(new[]{1}),
            "The placed town did not use the player street.");

        // Read the plan while the road network announces construction. The town
        // retires the project when the last segment has been published.
        int matched=0,singles=0,blocks=0,maxPlans=0,maxReserved=0,maxBlocks=0;
        map.Roads.Changed+=(path,added)=>{
            if(!added)return;
            var r=path.Road;
            if(town.PlannedStreets.Any(p=>p.type==(r.stagedArterial?RoadType.Arterial:r.type)&&
                Near(p.Start,r.Start)&&Near(p.End,r.End)))matched++;
        };
        TerrainMap copy=null;
        double time=session.Clock.Seconds,elapsed=0;
        for(int i=1;i<=36;i++)
        {
            int before=town.Roads.Count;
            map.Towns.Advance(time+=5.1,_=>false);
            int reserved=CheckReservations(town);
            int proposed=town.PlannedStreets.Count(p=>p.leg==2);
            if(i==1||proposed>maxBlocks||reserved>maxReserved)
                Debug.Log($"City review {i} planned {Classes(town.PlannedStreets.Select(p=>p.type))}, "+
                    $"{reserved} reservations, {proposed} potential blocks.");
            maxPlans=Math.Max(maxPlans,town.PlannedStreets.Count);
            maxReserved=Math.Max(maxReserved,reserved);
            maxBlocks=Math.Max(maxBlocks,proposed);
            if(town.Roads.Count>before)
            {
                var ids=town.Roads.Skip(before).ToArray();
                var built=ids.Select(id=>map.Roads.Roads[id].Road).ToArray();
                var d=town.LastDecision;
                Debug.Log($"City review {i} opened {Classes(built.Select(r=>r.type))} at {town.Homes.Count} homes. {d.reason}");
                Require(d.action=="Opened street"&&d.roadId==ids[0]&&ids.Skip(1).SequenceEqual(d.blockRoads??Array.Empty<int>()),
                    "The growth decision lost a road ID.");
                Require(built.All(r=>r.startRoadId!=0&&map.Roads.Roads.ContainsKey(r.startRoadId)&&
                    town.Limits.Contains(r.Start)&&town.Limits.Contains(r.End)),"A city street was disconnected or outside the city.");
                if(ids.Length==1)singles++;
                else
                {
                    Require(ids.Length==3&&Near(built[0].End,built[1].Start)&&Near(built[1].End,built[2].Start)&&
                        built[2].endRoadId!=0,"The town opened an incomplete block.");
                    blocks++;
                }
            }
            // A map-only load restores each town's remaining wait relative to zero.
            if(copy!=null)
            {
                copy.Towns.Advance(elapsed+=5.1,_=>false);
                Compare(map,copy,i);
            }
            else if(reserved>0)
            {
                copy=Reload(map);
                Compare(map,copy,i);
            }
            if(blocks>0&&singles>0&&elapsed>=60)break;
        }
        var roads=town.Roads.Skip(1).Select(id=>map.Roads.Roads[id].Road).ToArray();
        Debug.Log($"City road check at review {town.LastDecision.review}, {town.Homes.Count} homes. "+
            $"Peak plan {maxPlans} lines, {maxReserved} reservations, {maxBlocks} possible blocks. "+
            $"Opened {singles} singles, {blocks} whole blocks, {matched}/{roads.Length} planned segments. "+
            $"{Classes(roads.Select(r=>r.type))}, {roads.Count(r=>r.stagedArterial)} staged, {roads.Count(r=>r.turnaround)} turnarounds.");
        Require(elapsed>=10&&maxReserved>0,"No active street reservation survived a save and replay.");
        Require(singles>0&&blocks>0&&matched==roads.Length,"The test city did not build its surveyed street and block.");
        Compare(map,Reload(map),town.LastDecision.review);
    }

    static int CheckReservations(Town town)
    {
        var occupied=new Paths64();
        foreach(var home in town.Homes)
            foreach(var ring in home.parcel.boundary)
            {
                var path=new Path64();
                foreach(var v in ring.points)path.Add(Cm(v.x,v.z));
                occupied.Add(path);
            }
        int count=0;
        foreach(var line in town.PlannedStreets)
        {
            bool major=line.type is RoadType.Collector or RoadType.Arterial;
            Require(line.builtId==0&&Math.Abs(line.width-(major?RoadProfile.For(line.type).HalfWidth*2:0))<.001,
                "A surveyed street reserved the wrong width.");
            if(!major)continue;
            count++;
            var a=line.Start;var b=line.End;
            double dx=b.X-a.X,dz=b.Z-a.Z,scale=.5*line.width/Math.Sqrt(dx*dx+dz*dz);
            double x=dx*scale,z=dz*scale;
            var strip=new Path64{Cm(a.X-x+z,a.Z-z-x),Cm(b.X+x+z,b.Z+z-x),
                Cm(b.X+x-z,b.Z+z+x),Cm(a.X-x-z,a.Z-z+x)};
            var overlap=Clipper.Intersect(new Paths64{strip},occupied,FillRule.NonZero);
            Require(Math.Abs(Clipper.Area(overlap))<=.5,$"A home occupied reserved land at review {town.LastDecision.review}.");
        }
        return count;
    }

    static TerrainMap Reload(TerrainMap source)
    {
        string file=Path.Combine(Path.GetTempPath(),"County-city-road-"+Guid.NewGuid().ToString("N")+".json");
        try
        {
            source.Save(file);
            var copy=new TerrainMap(manualRoadsOnly:true);
            copy.Load(file);
            return copy;
        }
        finally{File.Delete(file);File.Delete(file+".tmp");}
    }

    static void Compare(TerrainMap source,TerrainMap copy,int review)
    {
        var a=source.Towns.Towns[1];var b=copy.Towns.Towns[1];
        Require(a.Roads.SequenceEqual(b.Roads)&&a.Roads.All(id=>
            JsonUtility.ToJson(source.Roads.Roads[id].Road)==JsonUtility.ToJson(copy.Roads.Roads[id].Road)),
            $"Street construction diverged after loading at review {review}.");
        Require(a.PlannedStreets.Select(p=>JsonUtility.ToJson(p)).SequenceEqual(b.PlannedStreets.Select(p=>JsonUtility.ToJson(p))),
            $"Surveyed streets diverged after loading at review {review}.");
        Require(a.Homes.Select(h=>JsonUtility.ToJson(h)).SequenceEqual(b.Homes.Select(h=>JsonUtility.ToJson(h)))&&
            JsonUtility.ToJson(a.LastDecision)==JsonUtility.ToJson(b.LastDecision),
            $"Housing or the growth decision diverged after loading at review {review}.");
    }

    static Point64 Cm(double x,double z)=>new(Math.Round(x*100),Math.Round(z*100));
    static bool Near(MapPoint a,MapPoint b)=>a.RelativeTo(b).sqrMagnitude<1;
    static string Classes(System.Collections.Generic.IEnumerable<RoadType> types)=>
        string.Join(", ",types.GroupBy(t=>t).Select(g=>$"{g.Count()} {g.Key}"));
    static void Require(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
}
