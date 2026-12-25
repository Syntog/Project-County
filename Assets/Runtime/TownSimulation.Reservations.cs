using System;
using System.Collections.Generic;
using Clipper2Lib;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownSimulation
    {
        // A future street is a constraint on new development, never an owned
        // parcel. The road builder, save loader and property index stay separate.
        sealed class ReservedStrip
        {
            internal readonly Path64 Outline;
            internal readonly FarmBounds Bounds;

            internal ReservedStrip(PlannedStreet street)
            {
                Outline=StripOutline(street.Start,street.End,street.width,true);
                Bounds=Land.Bounds(new Paths64{Outline});
            }
        }

        const int ReservationCell=512;
        readonly Dictionary<long,List<ReservedStrip>> reservedLand=new();
        readonly Dictionary<int,Dictionary<(double,double,double,double,float),ReservedStrip>> reservations=new();

        // Work in world doubles until quantizing the four corners, just as
        // parcels do. Square caps preserve turning space at future junctions.
        static Path64 StripOutline(MapPoint start,MapPoint end,float width,bool caps)
        {
            double dx=end.X-start.X,dz=end.Z-start.Z;
            double scale=.5*width/Math.Sqrt(dx*dx+dz*dz);
            double x=dx*scale,z=dz*scale;
            double alongX=caps?x:0,alongZ=caps?z:0;
            return Land.Path(new[]{
                new FarmVertex(start.X-alongX+z,start.Z-alongZ-x),
                new FarmVertex(end.X+alongX+z,end.Z+alongZ-x),
                new FarmVertex(end.X+alongX-z,end.Z+alongZ+x),
                new FarmVertex(start.X-alongX-z,start.Z-alongZ+x)});
        }

        internal bool ReservationFree(MapPoint start,MapPoint end,float width,bool newRoute=false)
        {
            if(!ValidPoint(start)||!ValidPoint(end)||!float.IsFinite(width)||width<=0||
                DistanceSquared(start,end)<.01)return false;
            var strip=new Paths64{StripOutline(start,end,width,true)};
            var box=Land.Bounds(strip);
            // New routes must respect enclosed blocks. A prior commitment was
            // already excluded from their lot surveys and can keep its corridor.
            if(newRoute&&map.ManualRoadsOnly&&CurrentBlocks)
                foreach(var block in Blocks)
                    if(box.Overlaps(block.Face.Box)&&Intersects(strip,block.Face.Land))return false;
            var occupied=new Paths64();
            CollectPropertyBlockers(box,occupied);
            CollectSurveys(box,occupied);
            map.Farms.CollectTownBlockers(box,occupied);
            return !Intersects(strip,occupied);
        }

        // Only the simulation thread edits or queries this index. Workers get
        // copies of the nearby path references. Published paths never mutate.
        internal void RefreshReservations(Town publishing=null)
        {
            if(publishing!=null)
            {
                UpdateReservations(publishing.Id,ProtectedStreets(publishing),publishing);
                return;
            }
            foreach(var id in new List<int>(reservations.Keys))
                if(!towns.ContainsKey(id))UpdateReservations(id,Array.Empty<PlannedStreet>(),null);
            foreach(var town in towns.Values)
                UpdateReservations(town.Id,ProtectedStreets(town),null);
        }

        // A completed lot survey holds its access during the permit window.
        // A distant line on a master plan has no land rights.
        static PlannedStreet[] ProtectedStreets(Town town)
        {
            List<PlannedStreet> protectedLines=null;
            if(town.Development.approaches.Length>0)
            {
                protectedLines=new List<PlannedStreet>(town.plans);
                protectedLines.AddRange(town.Development.approaches);
            }
            foreach(var project in town.Development.subdivisions)
            {
                if(!project.Committed&&project.stage!=SubdivisionStage.Planned)continue;
                protectedLines??=new List<PlannedStreet>(town.plans);
                foreach(var line in project.streets)
                {
                    var start=line.Start;
                    int pieces=line.curved?6:1;
                    for(int i=1;i<=pieces;i++)
                    {
                        double a=(double)i/pieces,b=1-a;
                        var p=line.curved?new MapPoint(b*b*line.x0+2*a*b*line.bendX+a*a*line.x1,
                            b*b*line.z0+2*a*b*line.bendZ+a*a*line.z1):line.End;
                        var strip=LineBetween(start,p,line.type,"Construction");
                        strip.width=ReservedWidth(line.type)+(line.curved?2:0);
                        protectedLines.Add(strip);
                        start=p;
                    }
                }
            }
            return protectedLines?.ToArray()??town.plans;
        }

        void UpdateReservations(int id,PlannedStreet[] plans,Town publishing)
        {
            reservations.TryGetValue(id,out var previous);
            if(previous==null&&plans.Length==0)return;
            var next=new Dictionary<(double,double,double,double,float),ReservedStrip>();
            FarmBounds? changed=null;
            foreach(var street in plans)
            {
                // Built streets already have a physical parcel corridor.
                if(street.builtId!=0||street.width<=0||street.curved||DistanceSquared(street.Start,street.End)<.01)continue;
                var key=(street.Start.X,street.Start.Z,street.End.X,street.End.Z,street.width);
                if(next.ContainsKey(key))continue;
                if(previous==null||!previous.TryGetValue(key,out var strip))
                {
                    strip=new ReservedStrip(street);
                    foreach(var cell in Cells(strip.Bounds))
                    {
                        if(!reservedLand.TryGetValue(cell,out var list))reservedLand.Add(cell,list=new());
                        list.Add(strip);
                    }
                    Include(strip.Bounds);
                }
                next.Add(key,strip);
            }
            if(previous!=null)foreach(var pair in previous)
            {
                if(next.ContainsKey(pair.Key))continue;
                var strip=pair.Value;
                foreach(var cell in Cells(strip.Bounds))
                {
                    var list=reservedLand[cell];
                    list.Remove(strip);
                    if(list.Count==0)reservedLand.Remove(cell);
                }
                Include(strip.Bounds);
            }
            if(!changed.HasValue)return;
            if(next.Count==0)reservations.Remove(id);else reservations[id]=next;
            var area=changed.Value;
            var samples=area.Samples;
            // Do not dirty the street planner itself when its results arrive.
            // The publishing review has not yet selected any house sites.
            if(founding!=null&&Affected(founding.Town))founding.Invalidated=true;
            foreach(var town in schedule)
            {
                if(!Affected(town))continue;
                town.Frontage.Invalidate(samples);
                if(town!=publishing&&town.Review!=null)town.Review.Invalidated=true;
            }
            foreach(var block in Blocks)
                if(block.Face.Box.Overlaps(area))block.Invalidate("Street plan changed");
            map.Farms.InvalidateFields(samples);

            bool Affected(Town town)
            {
                var box=town.Limits.SampleBounds;
                return box.MaxX>=samples.MinX&&box.MinX<=samples.MaxX&&box.MaxZ>=samples.MinZ&&box.MinZ<=samples.MaxZ;
            }

            void Include(FarmBounds b)
            {
                changed=changed is FarmBounds a?new FarmBounds(Math.Min(a.Left,b.Left),Math.Min(a.Bottom,b.Bottom),
                    Math.Max(a.Right,b.Right),Math.Max(a.Top,b.Top)):b;
            }
        }

        static int CellAt(double value)=>(int)Math.Floor(value/ReservationCell);
        static IEnumerable<long> Cells(FarmBounds area)
        {
            int left=CellAt(area.Left),right=CellAt(area.Right),top=CellAt(area.Top);
            for(int z=CellAt(area.Bottom);z<=top;z++)
            for(int x=left;x<=right;x++)yield return ClaimKey(x,z);
        }

        void CollectReservations(FarmBounds area,Paths64 result)
        {
            if(reservedLand.Count==0)return;
            foreach(long cell in Cells(area))
                if(reservedLand.TryGetValue(cell,out var strips))
                    foreach(var strip in strips)
                    {
                        var box=strip.Bounds;
                        if(!area.Overlaps(box))continue;
                        // Visit each strip only in the first shared cell.
                        if(cell==ClaimKey(CellAt(Math.Max(area.Left,box.Left)),CellAt(Math.Max(area.Bottom,box.Bottom))))
                            result.Add(strip.Outline);
                    }
        }

        internal void CollectSiteBlockers(FarmBounds area,Paths64 result,TownParcel own=null)
        {
            CollectPropertyBlockers(area,result);
            CollectReservations(area,result);
            CollectSurveys(area,result,own);
        }

        internal bool CrossesReservation(Paths64 shape)
        {
            if(reservedLand.Count==0||shape.Count==0)return false;
            var strips=new Paths64();
            CollectReservations(Land.Bounds(shape),strips);
            return Intersects(shape,strips);
        }

        internal bool FarmLaneReserved(RoadNetwork.Path path)=>
            (reservedLand.Count!=0&&CrossesReservation(Land.Road(path)))||IntersectsSurvey(Land.Road(path));

        bool PadReserved(MapPoint center,RoadNetwork.Station entry,float width,float depth)
        {
            // Match the three-metre foundation margin in OnBuildingPad.
            if(reservedLand.Count==0)return false;
            var strips=new Paths64();
            CollectReservations(new FarmBounds(center.X,center.Z,center.X,center.Z).Expanded((width+depth)*.5+6),strips);
            return strips.Count!=0&&Intersects(new Paths64{Land.Path(BuildingCorners(center,entry.Direction,
                width+6,depth+6))},strips);
        }

        internal bool DriveCrossesReservation(MapPoint start,MapPoint end,float width)
        {
            if(reservedLand.Count==0||DistanceSquared(start,end)<.01)return false;
            var strips=new Paths64();
            CollectReservations(new FarmBounds(Math.Min(start.X,end.X),Math.Min(start.Z,end.Z),
                Math.Max(start.X,end.X),Math.Max(start.Z,end.Z)).Expanded(width*.5+.01),strips);
            return strips.Count!=0&&Intersects(new Paths64{StripOutline(start,end,width,false)},strips);
        }

#if UNITY_EDITOR || COUNTY_CAPTURE_SMOKE
        public static void VerifyStreetReservations()
        {
            var map=new TerrainMap(manualRoadsOnly:true);
            var center=BlockPlanningCheck.SetUp(map,0);
            MapPoint At(double x,double z)=>new(center.X+x,center.Z+z);
            var sim=map.Towns;
            while(!sim.StepNetwork()){}
            var block=sim.Blocks[0];
            while(!sim.StepPlan(block,null)){}
            var homes=new List<TownHome>();
            foreach(var lot in block.Lots)
            {
                var box=Land.Bounds(Land.Paths(lot.home.parcel.boundary));
                if(box.Right<center.X-15||box.Left>center.X+15)homes.Add(lot.home);
                if(homes.Count==3)break;
            }
            Check(homes.Count==3,"Insufficient homes for the reservation survey.");
            sim.Receive(new TownRecord{id=1,x=center.X,z=center.Z,homes=homes.ToArray(),roads=new[]{1,2,3,4}});
            var town=sim.towns[1];
            var start=At(0,-91);
            var end=At(0,91);
            var street=new PlannedStreet{x0=start.X,z0=start.Z,x1=end.X,z1=end.Z,
                type=RoadType.Collector,project=1,reason="test"};
            town.plans=new[]{street};
            while(!sim.StepPlan(block,null)){}
            int before=block.Revision;
            Check(!sim.ReservationFree(start,end,RoadProfile.For(street.type).HalfWidth*2,newRoute:true),
                "A new reservation displaced a surveyed block.");
            sim.RefreshReservations(town);
            Check(block.Ready&&block.Revision==before&&!sim.CrossesReservation(Land.Yard(center)),
                "A conceptual connection reserved property.");
            var cached=new PreparedLot{SurveyArea=block.Face.Box.Samples};
            town.Frontage.Ready[(1,200,1)]=cached;
            street.width=RoadProfile.For(street.type).HalfWidth*2;
            sim.RefreshReservations(town);
            Check(!block.Ready&&block.Lots.Count==0&&town.Frontage.Ready.Count==0,
                "A changed plan left a stale lot or frontage.");
            var path=new RoadNetwork.Path(new RoadRecord{id=5,type=street.type,
                x0=start.X,z0=start.Z,x1=end.X,z1=end.Z,y0=160,y1=160});
            Check(sim.ReservationFree(start,end,street.width)&&!sim.BlocksRoad(path)&&sim.FarmLaneReserved(path),
                "The reservation confused ownership or road construction with private development.");
            Check(sim.OverlapsProperty(Land.Yard(center),includeReservations:true)&&!sim.OverlapsProperty(Land.Yard(center)),
                "A farmyard could claim the reserved street or the plan created a title.");
            Check(sim.DriveCrossesReservation(At(-40,94),At(40,94),3.3f)&&
                !sim.DriveCrossesReservation(At(-40,98),At(40,98),3.3f),"Incorrect square junction clearance.");
            var at=path.At(91);
            var site=new LotSite(path,91,1,at.Offset(FrontOffset(path)),0);
            Check(!sim.DriveCrossesReservation(at.Offset(20),DriveEdge(site,at),3.4f),
                "A future road could not serve its own frontage.");
            var survey=new ParcelSurvey(sim,site,100);
            while(!sim.StepPlan(block,null)){}
            Check(block.Lots.Count>0,"Reserving one street excluded an entire block.");
            foreach(var lot in block.Lots)
                Check(!sim.CrossesReservation(Land.Paths(lot.home.parcel.boundary))&&
                    !sim.DriveCrossesReservation(lot.home.Point,lot.home.parcel.Access,3.4f),
                    "An automatic parcel or driveway crossed a planned street.");
            sim.RefreshReservations();
            Check(block.Ready,"An unchanged plan discarded a completed survey.");
            town.plans=Array.Empty<PlannedStreet>();
            sim.RefreshReservations(town);
            var snapshot=new Paths64();
            survey.Collect(block.Face.Box,snapshot);
            Check(Intersects(Land.Yard(center),snapshot),"Releasing the plan mutated an in-flight snapshot.");
            Check(!block.Ready&&!sim.CrossesReservation(Land.Yard(center))&&
                !sim.ReservationFree(homes[0].Point,center,16),"Release left stale land or displaced an occupied home.");
            var yard=At(300,0);
            map.Farms.Receive(new FarmRecord{id=1,accessRoad=1,x=yard.X,z=yard.Z,parcels=Array.Empty<FarmParcel>()});
            Check(!sim.ReservationFree(At(280,0),At(320,0),16),"A future street crossed an occupied farmyard.");

            static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
        }
#endif
    }
}
