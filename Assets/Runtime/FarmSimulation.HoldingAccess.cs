using System;
using System.Collections.Generic;
using Clipper2Lib;
using Path=ProjectCounty.Foundation.RoadNetwork.Path;

namespace ProjectCounty.Foundation
{
    public sealed partial class FarmSimulation
    {
        // Connectivity is derived from the current road graph and parcel
        // outlines. Nothing here has to be stored in a save or sent to peers.
        internal sealed class HoldingAccess
        {
            internal readonly int RoadId,Working;
            internal readonly HashSet<int> reached=new();
            internal bool YardConnected=>RoadId!=0;
            internal int Reachable=>reached.Count;
            internal bool Complete=>YardConnected&&Working>0&&Reachable==Working;
            internal bool CanReach(int parcelId)=>reached.Contains(parcelId);
            internal HoldingAccess(int roadId,int working){RoadId=roadId;Working=working;}
        }

        sealed class AccessField
        {
            internal readonly int Id;
            internal readonly Paths64 Shape;
            internal readonly FarmBounds Bounds;
            Paths64 border;
            internal AccessField(int id,Paths64 shape)
            {
                Id=id;Shape=shape;Bounds=FarmPlotGeometry.Bounds(shape);
            }

            // A corner touching a corner cannot carry machinery. Allow the
            // small rounding gaps left by parcel clipping, but require a
            // shared edge roughly three metres wide.
            internal bool SharesEdge(Paths64 other)
            {
                const double units=FarmPlotGeometry.Units;
                border??=Clipper.InflatePaths(Shape,.25*units,JoinType.Round,EndType.Polygon);
                var contact=Clipper.Intersect(border,other,FillRule.NonZero);
                return Math.Abs(Clipper.Area(contact))>=.7*units*units;
            }

            internal bool Near(MapPoint target,double range,out MapPoint closest)
            {
                closest=default;
                if(!Bounds.Expanded(range).Contains(target))return false;
                const double u=FarmPlotGeometry.Units;
                double best=range*range;
                bool found=false;
                // A homestead carved from an inherited field is an inner ring.
                foreach(var edge in Shape)
                for(int i=0,j=edge.Count-1;i<edge.Count;j=i++)
                {
                    double a=edge[j].X/u,b=edge[j].Y/u;
                    double dx=edge[i].X/u-a,dz=edge[i].Y/u-b;
                    double len=dx*dx+dz*dz;
                    if(len<.0001)continue;
                    double t=Math.Clamp(((target.X-a)*dx+(target.Z-b)*dz)/len,0,1);
                    double x=a+t*dx,z=b+t*dz;
                    double d=(x-target.X)*(x-target.X)+(z-target.Z)*(z-target.Z);
                    if(d>best)continue;
                    found=true;best=d;closest=new MapPoint(x,z);
                }
                return found;
            }
        }

        readonly Dictionary<Farm,HoldingAccess> accessChecks=new();
        int accessRevision=-1;

        internal void InvalidateAccess(Farm farm=null)
        {
            if(farm!=null){accessChecks.Remove(farm);return;}
            accessChecks.Clear();
            accessRevision=map.Roads.TopologyRevision;
        }

        // An extension within one component can open a new entrance or
        // interrupt a driveway only near its footprint. The path bounds
        // already include a 125 m margin, wider than the longest driveway.
        internal void InvalidateAccessNear(List<Path> staged)
        {
            if(accessChecks.Count==0)return;
            foreach(var path in staged)
            {
                var area=path.Area;
                var bounds=new FarmBounds(area.MinX*TerrainMap.Spacing,area.MinZ*TerrainMap.Spacing,
                    area.MaxX*TerrainMap.Spacing,area.MaxZ*TerrainMap.Spacing);
                foreach(long key in Buckets(bounds))
                {
                    if(yards.TryGetValue(key,out var homes))
                        foreach(var farm in homes)
                            if(bounds.Contains(farm.Home))accessChecks.Remove(farm);
                    if(spatial.TryGetValue(key,out var plots))
                        foreach(var plot in plots)
                            if(bounds.Overlaps(plot.Bounds))accessChecks.Remove(plot.Owner);
                }
            }
        }

        internal HoldingAccess AccessFor(Farm farm)
        {
            if(accessRevision!=map.Roads.TopologyRevision)InvalidateAccess();
            if(!accessChecks.TryGetValue(farm,out var access))
                accessChecks[farm]=access=Evaluate(farm.Id,farm.Home,farm.AccessRoad,FieldsFor(farm));
            return access;
        }

        bool CanExtend(Farm farm,FarmParcel parcel,Paths64 piece)
        {
            var candidate=new AccessField(parcel.id,piece);
            // Adding land cannot remove the existing holding's routes. A
            // machine-width connection to a reachable field is sufficient.
            if(accessRevision==map.Roads.TopologyRevision&&
                accessChecks.TryGetValue(farm,out var access)&&access.Complete)
            {
                var b=candidate.Bounds.Expanded(.25);
                foreach(var plot in PlotsIn(b.Left,b.Bottom,b.Right,b.Top))
                    if(plot.Owner==farm&&access.CanReach(plot.Record.id)&&candidate.SharesEdge(plot.Paths))
                        return true;
            }
            var fields=FieldsFor(farm);
            fields.Add(candidate);
            return Evaluate(farm.Id,farm.Home,farm.AccessRoad,fields).Complete;
        }

        internal bool CanWork(FarmRecord record,Plot transfer=null)
        {
            if(record?.parcels==null||record.parcels.Length==0||!Valid(record,map.ExtentMetres))return false;
            var fields=new List<AccessField>(record.parcels.Length);
            foreach(var parcel in record.parcels)
                if(parcel.land!=FarmLand.Verge)
                    fields.Add(new AccessField(parcel.id,FarmPlotGeometry.Paths(parcel.rings)));
            var yard=new MapPoint(record.x,record.z);
            if(!Evaluate(record.id,yard,record.accessRoad,fields,transfer:transfer).Complete)return false;
            if(transfer!=null||farms.ContainsKey(record.id)||map.World==null||map.World.Recipe.version<12)return true;
            return KeepsApproaches(record,yard);
        }

        // PCW12. A field with legal frontage may occupy a neighbor's only
        // way to a rear parcel. Check the proposed ownership before either
        // the farm or its approach roads are published. Existing access can
        // change only within the longest driveway (42 m) of the new holding.
        bool KeepsApproaches(FarmRecord record,MapPoint yard)
        {
            var bounds=Around(yard,YardHalf);
            var proposed=new List<AccessField>(record.parcels.Length);
            foreach(var parcel in record.parcels)
            {
                var plot=new AccessField(parcel.id,FarmPlotGeometry.Paths(parcel.rings));
                proposed.Add(plot);
                bounds=new FarmBounds(Math.Min(bounds.Left,plot.Bounds.Left),Math.Min(bounds.Bottom,plot.Bounds.Bottom),
                    Math.Max(bounds.Right,plot.Bounds.Right),Math.Max(bounds.Top,plot.Bounds.Top));
            }
            bool Occupied(MapPoint point)
            {
                if(Math.Abs(point.X-yard.X)<=YardHalf&&Math.Abs(point.Z-yard.Z)<=YardHalf)return true;
                foreach(var plot in proposed)
                    if(plot.Bounds.Contains(point)&&FarmPlotGeometry.Contains(plot.Shape,point))return true;
                return false;
            }
            var nearby=new HashSet<Farm>();
            bounds=bounds.Expanded(42);
            foreach(long key in Buckets(bounds))
            {
                if(yards.TryGetValue(key,out var homes))
                    foreach(var farm in homes)if(bounds.Contains(farm.Home))nearby.Add(farm);
                if(spatial.TryGetValue(key,out var plots))
                    foreach(var plot in plots)if(bounds.Overlaps(plot.Bounds))nearby.Add(plot.Owner);
            }
            foreach(var farm in nearby)
                if(!Evaluate(farm.Id,farm.Home,farm.AccessRoad,FieldsFor(farm),occupied:Occupied).Complete)return false;
            return true;
        }

        static List<AccessField> FieldsFor(Farm farm,Dictionary<int,FarmParcel[]> replacements=null)
        {
            var fields=new List<AccessField>(farm.Fields.Count);
            foreach(var plot in farm.Fields)
            {
                if(plot.Record.land==FarmLand.Verge)continue;
                if(replacements!=null&&replacements.TryGetValue(plot.Record.id,out var pieces))
                {
                    // All daughters share the original ID until the road is
                    // accepted. Every working piece must still be accessible.
                    foreach(var piece in pieces)
                        if(piece.land!=FarmLand.Verge)
                            fields.Add(new AccessField(plot.Record.id,FarmPlotGeometry.Paths(piece.rings)));
                }
                else fields.Add(new AccessField(plot.Record.id,plot.Paths));
            }
            return fields;
        }

        internal bool PreservesAccess(Path road,FarmParcelChange[] cuts)
        {
            if(cuts==null||cuts.Length==0)return true;
            var affected=new Dictionary<int,Dictionary<int,FarmParcel[]>>();
            foreach(var cut in cuts)
            {
                if(!affected.TryGetValue(cut.farmId,out var fields))affected.Add(cut.farmId,fields=new());
                fields[cut.removedParcel]=cut.parcels;
            }
            foreach(var (id,replacements) in affected)
            {
                var farm=farms[id];
                var before=AccessFor(farm);
                if(!before.YardConnected)continue;
                var pieces=FieldsFor(farm,replacements);
                var after=Evaluate(id,farm.Home,farm.AccessRoad,pieces,road);
                if(!after.YardConnected)return false;
                foreach(var field in pieces)
                    if(before.CanReach(field.Id)&&!after.CanReach(field.Id))return false;
            }
            return true;
        }

        bool SameNetwork(Path a,Path b)=>map.Roads.SameNetwork(a,b);

        HoldingAccess Evaluate(int owner,MapPoint yard,int roadId,List<AccessField> fields,Path proposed=null,
            Plot transfer=null,Func<MapPoint,bool> occupied=null)
        {
            // The last leg of a remote lane can be kilometres away from
            // its parent road. Require an actual path out of the farmyard.
            if(!map.Roads.Roads.TryGetValue(roadId,out var entrance)||!ServesYard(entrance))
            {
                entrance=null;
                foreach(var candidate in map.Roads.PathsNear(yard,42))
                    if(ServesYard(candidate)){entrance=candidate;break;}
            }
            var result=new HoldingAccess(entrance?.Road.id??0,fields.Count);
            if(entrance==null)return result;
            bool newFrontage=false;
            if(proposed!=null&&PublicAccess(proposed))
                foreach(var j in proposed.Junctions)
                    foreach(var road in j.Roads.Keys)
                        if(road!=proposed&&SameNetwork(entrance,road))newFrontage=true;

            var reachable=new HashSet<AccessField>();
            var queue=new Queue<AccessField>();
            foreach(var field in fields)
                if(HasEntrance(field)){reachable.Add(field);queue.Enqueue(field);}
            while(queue.TryDequeue(out var from))
            {
                result.reached.Add(from.Id);
                var near=from.Bounds.Expanded(.25);
                foreach(var to in fields)
                    if(!reachable.Contains(to)&&near.Overlaps(to.Bounds)&&from.SharesEdge(to.Shape))
                    {reachable.Add(to);queue.Enqueue(to);}
            }
            foreach(var field in fields)
                if(!reachable.Contains(field))result.reached.Remove(field.Id);
            return result;

            bool ServesYard(Path road)
            {
                if(!PublicAccess(road)||!CanReachNetwork(road))return false;
                if(road.Junctions.Count==0&&(road.Road.farmConnector||
                    road.Road.startRoadId!=0||road.Road.endRoadId!=0))return false;
                var entry=road.Nearest(yard);
                return Distance(entry.Point,yard)<=42&&Open(yard,entry.Point,road.Profile.HalfWidth);
            }

            bool HasEntrance(AccessField field)
            {
                if(field.Near(yard,30,out var point)&&Open(point,yard,0))return true;
                if(newFrontage&&field.SharesEdge(FarmPlotGeometry.Road(proposed)))return true;
                double reach=Math.Max(field.Bounds.Width,field.Bounds.Height)*.5+20;
                foreach(var road in map.Roads.PathsNear(field.Bounds.Center,reach))
                {
                    if(!PublicAccess(road)||!SameNetwork(entrance,road))continue;
                    if(field.SharesEdge(FarmPlotGeometry.Road(road)))return true;
                    // Short access spurs deliberately stop ten metres before a field.
                    if(road.Profile.Gravel&&field.Near(road.Road.End,12,out point)&&
                        Open(point,road.Road.End,road.Profile.HalfWidth))return true;
                }
                return false;
            }

            bool Open(MapPoint start,MapPoint end,float trim)
            {
                double length=Distance(start,end);
                double run=length-trim;
                if(run<=0)return true;
                int steps=(int)Math.Ceiling(run/2);
                for(int i=0;i<steps;i++)
                {
                    double t=run*(i+.5)/(steps*length);
                    var p=new MapPoint(start.X+(end.X-start.X)*t,start.Z+(end.Z-start.Z)*t);
                    if(map.WaterKind(p.X,p.Z)!=0||map.Roads.CoversPavement(p)||map.Towns.OwnsPoint(p))return false;
                    if(occupied!=null&&occupied(p))return false;
                    if(proposed!=null&&FarmPlotGeometry.Contains(FarmPlotGeometry.Road(proposed),p))return false;
                    // Evaluate both sides of a transfer against the proposed
                    // ownership while the map still shows the original owner.
                    if(transfer!=null&&PlotAt(p)==transfer)
                    {
                        if(transfer.Owner.Id==owner)return false;
                        continue;
                    }
                    var other=At(p);
                    if(other!=null&&other.Id!=owner)return false;
                }
                return true;
            }
        }
    }
}
