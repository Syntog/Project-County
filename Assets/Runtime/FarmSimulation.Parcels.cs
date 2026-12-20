using System;
using System.Collections.Generic;
using Clipper2Lib;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class FarmSimulation
    {
        internal bool BlocksRoad(RoadNetwork.Path path)
        {
            if(farms.Count==0)return false;
            double pad=path.Profile.HalfWidth+8;
            var previous=path.Stations[0].Point;
            foreach(var at in path.Stations)
            {
                if(path.Road.structure==RoadStructure.Tunnel&&path.OnSpan(at.Distance))continue;
                if(!path.Road.farmConnector)
                {
                    if(YardAt(at.Point,pad)!=null)return true;
                    continue;
                }
                // Survey segments can be 96 m long. Test yards along each
                // segment continuously, skipping empty buckets in one lookup.
                var end=at.Point;
                double dx=end.X-previous.X,dz=end.Z-previous.Z;
                int right=Bucket(Math.Max(previous.X,end.X)+pad),top=Bucket(Math.Max(previous.Z,end.Z)+pad);
                for(int x=Bucket(Math.Min(previous.X,end.X)-pad);x<=right;x++)
                for(int z=Bucket(Math.Min(previous.Z,end.Z)-pad);z<=top;z++)
                {
                    if(!yards.TryGetValue(Key(x,z),out var nearby))continue;
                    foreach(var farm in nearby)
                    {
                        double px=farm.Home.X-previous.X,pz=farm.Home.Z-previous.Z;
                        if(px<Math.Min(0,dx)-pad||px>Math.Max(0,dx)+pad||
                            pz<Math.Min(0,dz)-pad||pz>Math.Max(0,dz)+pad)continue;
                        // The separating axis perpendicular to this segment.
                        if(Math.Abs(px*dz-pz*dx)<=pad*(Math.Abs(dx)+Math.Abs(dz)))return true;
                    }
                }
                previous=end;
            }
            return false;
        }

        internal FarmParcelChange[] PlanCuts(RoadNetwork.Path path)
        {
            if(!HasPlots)return Array.Empty<FarmParcelChange>();
            var b=path.Area;
            var candidates=PlotsIn(b.MinX*TerrainMap.Spacing,b.MinZ*TerrainMap.Spacing,
                b.MaxX*TerrainMap.Spacing,b.MaxZ*TerrainMap.Spacing);
            Paths64 corridor=null;
            var changes=new List<FarmParcelChange>();
            foreach(var plot in candidates)
            {
                corridor??=FarmPlotGeometry.Road(path);
                var overlap=Clipper.Intersect(plot.Paths,corridor,FillRule.NonZero);
                if(FarmPlotGeometry.Acres(overlap)<.00003)continue;
                var pieces=new List<FarmParcel>();
                foreach(var piece in FarmPlotGeometry.Parts(ClipType.Difference,plot.Paths,corridor))
                {
                    double acres=FarmPlotGeometry.Acres(piece);
                    if(acres<.00003)continue;
                    var land=plot.Record.land;
                    if(land is (FarmLand.Wheat or FarmLand.Pasture or FarmLand.Orchard)&&
                        (acres<.65||!FarmPlotGeometry.HasWorkingWidth(piece)))land=FarmLand.Verge;
                    pieces.Add(new FarmParcel{id=pieces.Count==0?plot.Record.id:0,land=land,
                        rowAngle=plot.Record.rowAngle,rings=FarmPlotGeometry.Rings(piece)});
                }
                changes.Add(new FarmParcelChange{farmId=plot.Owner.Id,removedParcel=plot.Record.id,parcels=pieces.ToArray()});
            }
            return changes.ToArray();
        }

        internal void ApplyCuts(FarmParcelChange[] changes)
        {
            if(changes==null)return;
            foreach(var change in changes)
            {
                if(change==null||change.parcels==null||!farms.TryGetValue(change.farmId,out var farm)||
                    !farm.byId.TryGetValue(change.removedParcel,out var old))continue;
                Remove(farm,old);
                foreach(var parcel in change.parcels)
                {
                    if(parcel.id==0)parcel.id=farm.NextParcel;
                    Claim(farm,parcel);
                }
                Changed?.Invoke(farm,null);
            }
        }

        internal bool CanReceiveCuts(FarmParcelChange[] changes)
        {
            if(changes==null)return true;
            var removed=new HashSet<(int,int)>();
            var claimed=new HashSet<(int,int)>();
            foreach(var change in changes)
            {
                if(change==null||change.parcels==null||!farms.TryGetValue(change.farmId,out var farm)||
                    !farm.byId.ContainsKey(change.removedParcel)||!removed.Add((change.farmId,change.removedParcel)))
                    return false;
                foreach(var parcel in change.parcels)
                    if(!ValidParcel(parcel,map.ExtentMetres)||!claimed.Add((change.farmId,parcel.id))||
                        (parcel.id!=change.removedParcel&&farm.byId.ContainsKey(parcel.id)))return false;
            }
            return true;
        }

        static FarmParcel[] StarterParcels(int id,Paths64 first,Paths64 second,float angle)
        {
            var plots=new[]{NewParcel(id,1,first,angle),NewParcel(id,2,second,angle)};
            if(plots[0].land==FarmLand.Woodland&&plots[1].land==FarmLand.Woodland)plots[0].land=FarmLand.Pasture;
            return plots;
        }

        static FarmParcel NewParcel(int farm,int id,Paths64 paths,float angle)
        {
            float use=FarmPlotGeometry.Roll(unchecked((uint)farm*73856093u+(uint)id*19349663u));
            var land=NewFieldIsWoodland(farm,id)?FarmLand.Woodland:
                use<.24f?FarmLand.Pasture:use<.31f?FarmLand.Orchard:FarmLand.Wheat;
            return new FarmParcel{id=id,land=land,rowAngle=angle,rings=FarmPlotGeometry.Rings(paths)};
        }

        void Claim(Farm farm,FarmParcel parcel)
        {
            if(farm.byId.ContainsKey(parcel.id))return;
            var plot=new Plot(farm,parcel);
            farm.fields.Add(plot);farm.byId.Add(parcel.id,plot);
            farm.Frontier=null;
            farm.NextParcel=Math.Max(farm.NextParcel,parcel.id+1);
            Account(plot,1);
            foreach(long key in Buckets(plot.Bounds))
            {
                if(!spatial.TryGetValue(key,out var list))spatial.Add(key,list=new List<Plot>());
                list.Add(plot);
            }
            LandChanged?.Invoke(plot.Bounds.Samples);
        }

        void Remove(Farm farm,Plot plot)
        {
            farm.fields.Remove(plot);farm.byId.Remove(plot.Record.id);
            farm.Frontier=null;
            Account(plot,-1);
            foreach(long key in Buckets(plot.Bounds))
                if(spatial.TryGetValue(key,out var list))
                {
                    list.Remove(plot);
                    if(list.Count==0)spatial.Remove(key);
                }
            LandChanged?.Invoke(plot.Bounds.Samples);
        }

        void Account(Plot plot,int delta)
        {
            InvalidateAccess(plot.Owner);
            plot.Owner.usage[(int)plot.Record.land]+=plot.Acres*delta;
            // Some legacy parcels include the yard in the field boundary.
            if(plot.Bounds.Overlaps(Around(plot.Owner.Home,YardHalf)))
                plot.Owner.YardAcres-=delta*FarmPlotGeometry.Acres(Clipper.Intersect(plot.Paths,
                    FarmPlotGeometry.Yard(plot.Owner.Home),FillRule.NonZero));
            plot.Owner.Acres+=plot.Acres*delta;
            if(plot.Record.land==FarmLand.Pasture)plot.Owner.PastureCount+=delta;
            if(plot.Record.land==FarmLand.Orchard)plot.Owner.OrchardCount+=delta;
            if(plot.Record.land==FarmLand.Woodland)plot.Owner.WoodlandCount+=delta;
            if(plot.Record.land==FarmLand.Wheat)plot.Owner.WheatCount+=delta;
        }

        internal void Receive(FarmRecord record)
        {
            if(!Valid(record,map.ExtentMetres))return;
            if(!farms.TryGetValue(record.id,out var farm))
            {
                farm=new Farm(record,now);
                farms.Add(farm.Id,farm);
                schedule.Add((farm.Due,farm.Id));
                nextId=Math.Max(nextId,farm.Id+1);
                long key=Key(Bucket(farm.Home.X),Bucket(farm.Home.Z));
                if(!yards.TryGetValue(key,out var nearby))yards.Add(key,nearby=new List<Farm>());
                nearby.Add(farm);
                map.Towns.FarmAdded(farm);
                LandChanged?.Invoke(Around(farm.Home,YardHalf).Samples);
            }
            farm.NextParcel=Math.Max(farm.NextParcel,record.nextParcel);
            var parcels=Legacy(record)?Migrate(record,farm):record.parcels??Array.Empty<FarmParcel>();
            foreach(var parcel in parcels)Claim(farm,parcel);
            Changed?.Invoke(farm,parcels);
        }

        static bool Legacy(FarmRecord record)=>record.fields is {Length:>0}&&record.parcels is null or {Length:0};

        FarmParcel[] Migrate(FarmRecord record,Farm farm)
        {
            var area=new Paths64();
            foreach(var cell in record.fields)
            {
                double left=cell.x*LegacyFieldSize,bottom=cell.z*LegacyFieldSize;
                if(cell.outline is {Length:>=3})area.Add(FarmPlotGeometry.Path(cell.outline));
                else area.AddRange(FarmPlotGeometry.Box(new FarmBounds(left,bottom,left+LegacyFieldSize,bottom+LegacyFieldSize)));
            }
            area=Clipper.Union(area,FillRule.NonZero);
            var result=new List<FarmParcel>();
            Vector2 along=new(1,0);
            if(map.Roads.Roads.TryGetValue(farm.AccessRoad,out var road))
            {
                along=road.Stations[0].Direction;
                if(map.Roads.Roads.TryGetValue(road.Road.startRoadId,out var parent))along=parent.Nearest(farm.Home).Direction;
            }
            var normal=new Vector2(-along.y,along.x);
            float angle=Mathf.Atan2(along.y,along.x);
            foreach(var component in FarmPlotGeometry.Parts(ClipType.Union,area))
            {
                FarmBounds b=FarmPlotGeometry.Bounds(component);
                var nearby=new Paths64();
                foreach(var route in map.Roads.PathsNear(b.Center,Math.Max(b.Width,b.Height)*.5+40))
                    nearby.AddRange(FarmPlotGeometry.Road(route));
                var rural=Clipper.Difference(component,nearby,FillRule.NonZero);
                MapPoint center=b.Center;
                double reach=b.Width+b.Height+2;
                double min=double.PositiveInfinity,max=double.NegativeInfinity;
                foreach(var p in component[0])
                {
                    double position=(p.X/FarmPlotGeometry.Units-center.X)*along.x+(p.Y/FarmPlotGeometry.Units-center.Z)*along.y;
                    min=Math.Min(min,position);max=Math.Max(max,position);
                }
                for(double start=min-.1;start<max;)
                {
                    double end=start+195+FarmPlotGeometry.Roll((uint)(record.id*31+result.Count))*140;
                    if(max-end<75)end=max+.1;
                    var a=FarmPlotGeometry.Move(center,along,start);
                    var c=FarmPlotGeometry.Move(center,along,end);
                    var strip=new Paths64{FarmPlotGeometry.Path(new[]{new FarmVertex(FarmPlotGeometry.Move(a,normal,-reach)),
                        new FarmVertex(FarmPlotGeometry.Move(c,normal,-reach)),new FarmVertex(FarmPlotGeometry.Move(c,normal,reach)),
                        new FarmVertex(FarmPlotGeometry.Move(a,normal,reach))})};
                    foreach(var piece in FarmPlotGeometry.Parts(ClipType.Intersection,rural,strip))
                    {
                        if(FarmPlotGeometry.Acres(piece)<.00003)continue;
                        result.Add(new FarmParcel{id=result.Count+1,rowAngle=angle,
                            land=FarmPlotGeometry.Acres(piece)<.65||!FarmPlotGeometry.HasWorkingWidth(piece)?FarmLand.Verge:FarmLand.Wheat,
                            rings=FarmPlotGeometry.Rings(piece)});
                    }
                    start=end;
                }
            }
            return result.ToArray();
        }

        internal FarmRecord Export(Farm farm,FarmParcel[] selected=null)
        {
            if(selected==null)
            {
                selected=new FarmParcel[farm.fields.Count];
                for(int i=0;i<selected.Length;i++)selected[i]=farm.fields[i].Record;
            }
            return new FarmRecord{id=farm.Id,operatorId=farm.OperatorId,accessRoad=farm.AccessRoad,x=farm.Home.X,z=farm.Home.Z,heading=farm.Heading,
                wait=Math.Clamp(farm.Due-now,0,GrowthInterval),review=farm.Review,nextParcel=farm.NextParcel,parcels=selected};
        }

        internal FarmRecord[] Export()
        {
            var records=new FarmRecord[farms.Count];
            int i=0;
            foreach(var farm in farms.Values)
            {
                var record=records[i++]=Export(farm);
                // Save the last committed state. Re-run the same seeded review
                // on load if its field was still being surveyed when saved.
                foreach(var job in pendingFields)
                    if(job.Holding?.id==record.id&&job.Holding.review==record.review&&!job.Invalidated)
                    {
                        record.review=Math.Max(0,record.review-1);
                        record.wait=0;
                        break;
                    }
            }
            return records;
        }

        // Farm time stops while automatic farming is off. Keep these timers relative
        // to that clock, and resume the survey queue at the same road and seed.
        [Serializable] internal sealed class SavedSchedule
        {
            [Serializable] internal struct Cooldown { public double x,z,wait; }
            public double surveyWait,foundingWait;
            public int surveyTurn,regionSite;
            public int[] roads;
            public Cooldown[] cooldowns;
            public bool wasSimulating,preferGrowth;

            internal bool Valid(int nextRoadId,int farmCount,double extent=TerrainMap.Extent)
            {
                if(!(surveyWait>=0&&surveyWait<=2&&foundingWait>=0&&foundingWait<=2)||
                    surveyTurn<0||regionSite<0||roads==null||cooldowns==null||cooldowns.Length>farmCount)return false;
                var seen=new HashSet<int>();
                foreach(int id in roads)if(id<=0||id>=nextRoadId||!seen.Add(id))return false;
                foreach(var entry in cooldowns)
                    if(!InMap(entry.x,entry.z,extent)||!(entry.wait>=0&&entry.wait<=5))return false;
                return true;
            }
        }

        internal SavedSchedule ExportSchedule()
        {
            var cooldowns=new List<SavedSchedule.Cooldown>();
            foreach(var (home,until) in foundingCooldowns)
                if(until>now)cooldowns.Add(new SavedSchedule.Cooldown{x=home.X,z=home.Z,wait=Math.Min(5,until-now)});
            return new SavedSchedule{
                surveyWait=Math.Clamp(nextSurvey-now,0,2),foundingWait=Math.Clamp(nextFounding-now,0,2),
                surveyTurn=surveyTurn,regionSite=regionSite,roads=surveys.ToArray(),cooldowns=cooldowns.ToArray(),
                wasSimulating=wasSimulating,preferGrowth=preferGrowth};
        }

        internal void Replace(FarmRecord[] records,double seconds=0,SavedSchedule saved=null)
        {
            now=0;
            lastSimulationTime=saved==null?double.NaN:seconds;
            wasSimulating=saved?.wasSimulating??false;
            farms.Clear();spatial.Clear();yards.Clear();schedule.Clear();nextId=1;nextFounding=now+2;
            InvalidateAccess();
            foundingCooldowns.Clear();
            map.Towns.FarmsReset();
            Reset?.Invoke();
            if(records!=null)foreach(var record in records)Receive(record);
            if(saved==null){ResetSurveys();return;}
            CancelRemoteSurvey();
            surveys.Clear();surveyedRoads.Clear();
            foreach(int id in saved.roads){surveys.Enqueue(id);surveyedRoads.Add(id);}
            foreach(var entry in saved.cooldowns)foundingCooldowns.Enqueue((new MapPoint(entry.x,entry.z),now+entry.wait));
            nextSurvey=now+saved.surveyWait;
            nextFounding=now+saved.foundingWait;
            surveyTurn=saved.surveyTurn;regionSite=saved.regionSite;
            preferGrowth=saved.preferGrowth;
        }

        static bool Valid(FarmRecord record,double extent)
        {
            if(record==null||record.id<=0||record.id==int.MaxValue||record.operatorId<0||record.accessRoad<=0||record.review<0||
                record.nextParcel<0||record.nextParcel==int.MaxValue||!InMap(record.x,record.z,extent)||
                !float.IsFinite(record.heading)||!double.IsFinite(record.wait)||
                record.wait<0||record.wait>GrowthInterval||record.fields==null&&record.parcels==null)return false;
            if(!Legacy(record))
            {
                var ids=new HashSet<int>();
                if(record.parcels!=null)foreach(var parcel in record.parcels)
                    if(!ValidParcel(parcel,extent)||!ids.Add(parcel.id))return false;
                return true;
            }
            foreach(var cell in record.fields)
            {
                if(cell.x<0||cell.z<0||(cell.x+1d)*LegacyFieldSize>extent||
                    (cell.z+1d)*LegacyFieldSize>extent)return false;
                if(cell.outline==null||cell.outline.Length==0)continue;
                if(cell.outline.Length is <3 or >128)return false;
                foreach(var vertex in cell.outline)if(!InMap(vertex.x,vertex.z,extent))return false;
            }
            return true;
        }

        internal static bool ValidParcel(FarmParcel parcel,double extent=TerrainMap.Extent)
        {
            if(parcel==null||parcel.id<=0||parcel.id>=int.MaxValue-1||
                (uint)parcel.land>(uint)FarmLand.Orchard||!float.IsFinite(parcel.rowAngle)||parcel.rings==null||
                parcel.rings.Length is <1 or >128)return false;
            foreach(var ring in parcel.rings)
            {
                if(ring?.points==null||ring.points.Length is <3 or >8192)return false;
                foreach(var p in ring.points)if(!InMap(p.x,p.z,extent))return false;
            }
            return true;
        }

        bool InMap(double x,double z)=>InMap(x,z,map.ExtentMetres);
        static bool InMap(double x,double z,double extent)=>double.IsFinite(x)&&double.IsFinite(z)&&x>=0&&z>=0&&
            x<=extent&&z<=extent;

        internal static bool ValidSnapshot(FarmRecord[] records,double extent=TerrainMap.Extent)
        {
            if(records==null)return true;
            var ids=new HashSet<int>();
            foreach(var record in records)
                if(!Valid(record,extent)||!ids.Add(record.id))return false;
            foreach(var record in records)
                if(record.operatorId!=0&&record.operatorId!=record.id)ids.Remove(record.id);
            foreach(var record in records)
                if(record.operatorId!=0&&!ids.Contains(record.operatorId))return false;
            return true;
        }
    }
}
