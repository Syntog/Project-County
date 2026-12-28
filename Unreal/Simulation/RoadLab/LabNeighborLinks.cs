using System;
using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;
using UnityEngine;
using Road=ProjectCounty.Foundation.RoadNetwork.Path;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;
using Lab=RoadLab.Tuning;

namespace ProjectCounty.Foundation;

public sealed partial class TownSimulation
{
    internal sealed record Passage(PlannedStreet Landing,Paths64 Strip,FarmBounds Box,int NeighborId);
    bool OnCrossing(TownHome h)
    {
        if(crossings.Count==0)return false;
        var shape=Land.Paths(h.parcel.boundary);
        var box=Land.Bounds(shape);
        return crossings.Exists(c=>box.Overlaps(c.Box)&&Intersects(shape,c.Strip));
    }

    sealed partial class PlanSurvey
    {
        readonly Dictionary<PlannedStreet,Road> adjacentRoads=new();

        // Include the approved geometry even if an adjacent crew has not
        // finished. The plan owns its own IDs, independent of build order.
        void CopyAdjoiningPlans()
        {
            foreach(var s in cell.Sides)
            {
                if(!sim.platted.TryGetValue(s.Other,out var owner)||owner.Hold!=null)continue;
                foreach(var line in owner.Lines)
                {
                    if(owner.SurveyRecords.TryGetValue(line,out var record))
                    {
                        record.id=next++;
                        if(!trial.Add(record,false))throw new InvalidOperationException("Invalid adjacent road plan.");
                        adjacentRoads[line]=trial.Roads[record.id];
                    }
                    else if(trial.Roads.TryGetValue(line.builtId,out var street))adjacentRoads[line]=street;
                }
            }
        }

        readonly record struct Landing(MapPoint Point,Vector2 Tangent,Road Road,PlannedStreet Line,RoadNetwork.Junction Node)
        {
            internal bool Fits(Vector2 direction)=>Math.Abs(Vector2.Dot(Tangent,direction))<.61&&
                (Node==null||Node.Arms.All(a=>Vector2.Dot(a.Direction,direction)<.65));
        }

        // Find viable points on the outer local streets, preferring the open
        // arm of an existing T. Leave the major roads to the corridor survey.
        IEnumerable<Landing> Landings(PlannedStreet line,Road road,Border border,double limit)
        {
            if(road==null||line.type!=RoadType.LocalStreet||line.turnaround)return Array.Empty<Landing>();
            var along=Axis(border.A,border.B);
            var normal=LeftOf(along);
            var options=new List<Landing>();
            double previous=0;
            double spacing=Math.Max(37,Lab.D("localJunction")+1);
            foreach(var node in road.Junctions.OrderBy(j=>j.Roads[road]))
            {
                double d=node.Roads[road];
                Gap(d);
                if(node.Arms.Length is 2 or 3&&node.Arms.All(a=>a.Road.Road.type==RoadType.LocalStreet))
                    Add(d,node);
                previous=d;
            }
            Gap(road.Length);
            return options;

            void Gap(double end)
            {
                if(end-previous<spacing*2)return;
                double center=(end+previous)*.5;
                Add(center,null);
                if(end-previous>spacing*4)
                {
                    Add((previous+center)*.5,null);
                    Add((center+end)*.5,null);
                }
            }
            void Add(double d,RoadNetwork.Junction node)
            {
                var station=road.At((float)d);
                double x=Projection(border.A,station.Point,along);
                if(x< -65||x>border.Length+65||Math.Abs(Projection(border.A,station.Point,normal))>limit)return;
                options.Add(new(node?.Point??station.Point,station.Direction,road,line,node));
            }
        }

        void LinkNeighbors(int firstId)
        {
            double limit=Math.Min(450,scale*.48);
            int localCount=plan.Lines.Count;
            foreach(var border in cell.Sides.OrderByDescending(s=>s.Length))
            {
                if(border.Length<235||!sim.platted.TryGetValue(border.Other,out var older)||older.Hold!=null)continue;
                if(RollAt(17403+border.Other.X)>=Lab.Fraction("planLinks"))continue;
                var near=new List<Landing>();
                var far=new List<Landing>();
                for(int i=plan.Framework;i<localCount;i++)
                    near.AddRange(Landings(plan.Lines[i],trial.Roads[firstId+i],border,limit));
                foreach(var street in older.Lines)
                    if(!older.Passages.ContainsKey(street))
                        far.AddRange(Landings(street,adjacentRoads.GetValueOrDefault(street),border,limit));
                var pairs=new List<(double cost,Landing a,Landing b)>();
                var across=Axis(border.A,border.B);
                var normal=LeftOf(across);
                foreach(var a in near)
                foreach(var b in far)
                {
                    double length=SpanLength(a.Point,b.Point);
                    if(length<79||length>limit)continue;
                    var dir=Axis(a.Point,b.Point);
                    if(!a.Fits(dir)||!b.Fits(-dir)||Vector2.Dot(dir,normal)>-.62)continue;
                    double d=Projection(border.A,a.Point,normal)/-Vector2.Dot(dir,normal);
                    double x=Projection(border.A,Offset(a.Point,dir,d),across);
                    if(d<10||length-d<10||x<42||x>border.Length-42)continue;
                    double turns=Math.Abs(Vector2.Dot(dir,a.Tangent))+Math.Abs(Vector2.Dot(dir,b.Tangent));
                    double cost=length+100*turns+(a.Node==null?24:0)+(b.Node==null?24:0);
                    pairs.Add((cost,a,b));
                }
                int attempts=0;
                foreach(var (_,a,b) in pairs.OrderBy(x=>x.cost))
                {
                    // Cross only open land. Never cut through a third road
                    // or take an occupied parcel for a shortcut.
                    double length=SpanLength(a.Point,b.Point);
                    var mid=Middle(a.Point,b.Point);
                    var nearby=trial.PathsNear(mid,length*.5+48).ToArray();
                    bool clear=true;
                    for(double d=42;d<length-40&&clear;d+=22)
                    {
                        var p=BetweenPoints(a.Point,b.Point,d/length);
                        clear=!nearby.Any(r=>DistanceSquared(p,r.Nearest(p).Point)<30*30);
                    }
                    if(!clear)continue;
                    if(++attempts>2)break;
                    var road=Try(a.Point,b.Point,RoadType.LocalStreet,"Connect local streets across neighborhoods");
                    if(road==null)continue;
                    var strip=Land.Road(road);
                    plan.Passages[plan.Lines[^1]]=new(b.Line,strip,Land.Bounds(strip),older.Id);
                    break;
                }
            }
        }
    }
}
