using System;
using System.Collections.Generic;
using Clipper2Lib;
using UnityEngine;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownSimulation
    {
        const int MaxPropertyChanges=8;

        // Surveying is read-only, even across a frame break. Only an accepted
        // project can change title, after running the same checks again.
        sealed class Acquisition
        {
            internal readonly List<(int index,Claim original,Claim replacement)> Changes=new();
            internal int Trimmed=>Changes.Count-Demolished;
            internal int Demolished=>Removal<0?0:1;
            internal bool Changed=>Changes.Count>0;
            internal int Removal=-1;

            internal bool Current(Town town)
            {
                foreach(var change in Changes)
                    if(change.index>=town.Claims.Count||town.Claims[change.index]!=change.original)return false;
                return true;
            }

            // Replace only references in a local survey snapshot. A preview
            // can yield or be cancelled without affecting ownership.
            internal void Project(FarmBounds box,Paths64 blockers)
            {
                foreach(var (_,original,replacement) in Changes)
                {
                    if(!box.Overlaps(original.Bounds))continue;
                    foreach(var ring in original.Shape)blockers.Remove(ring);
                    if(replacement!=null)blockers.AddRange(replacement.Shape);
                }
            }
        }

        bool SurveyAcquisition(Town town,RoadRequest request,Func<MapPoint,bool> wet,bool allowDemolition,
            out RoadNetwork.Path path,out Acquisition acquisition,StreetReview diagnostic=null)
        {
            acquisition=null;
            if(!TryStreet(request,town.Limits,wet,out path,inspectProperty:true,diagnostic:diagnostic))return false;
            if(CheckProperties(town,path,allowDemolition,out acquisition))return true;
            diagnostic?.Reject(request,"Property acquisition not feasible",path);
            return false;
        }

        bool CheckProperties(Town town,RoadNetwork.Path path,bool allowDemolition,out Acquisition acquisition)
        {
            acquisition=new Acquisition();
            // Road() includes the verge and full future arterial width when
            // the initial pavement is a two-lane collector.
            var corridor=Land.Road(path);
            Paths64 clearance=null;
            foreach(var claim in ClaimsIn(Land.Bounds(corridor)))
            {
                if(!Intersects(corridor,claim.Shape))continue;
                var road=path.Road;
                if(road.turnaround||road.startRoadId==0||claim.Rural!=null||
                    acquisition.Changes.Count>=MaxPropertyChanges)return false;
                int index=town.Claims.IndexOf(claim);
                // Workplaces, rural properties and neighboring cities cannot be
                // acquired through a city's housing list. Farms are checked by TryStreet.
                if(index<0||claim.Boundary is not {Length:>0})return false;
                var home=town.homes[index]; // Upgrades can change the house after its original claim.
                clearance??=Clipper.InflatePaths(corridor,3,JoinType.Miter,EndType.Polygon);
                if(!TrimProperty(home,claim,clearance,out var retained,out bool displaced))
                {
                    // Reserve demolition for an important project displacing
                    // the building or severing its access. Never raze a row.
                    if(!allowDemolition||!displaced||acquisition.Demolished!=0||
                        town.homes.Count<=MinimumDensity||!Major(road.type))return false;
                    acquisition.Removal=index;
                }
                acquisition.Changes.Add((index,claim,retained));
            }
            acquisition.Changes.Sort((a,b)=>a.index.CompareTo(b.index));
            return true;
        }

        bool TrimProperty(TownHome home,Claim claim,Paths64 cut,out Claim replacement,out bool displaced)
        {
            replacement=null;
            displaced=false;
            var lot=home.parcel;
            if(!map.Roads.Roads.TryGetValue(lot.roadId,out var street))return false;
            var entry=street.Nearest(lot.Access);
            var normal=new Vector2(-entry.Direction.y,entry.Direction.x);
            int side=Vector2.Dot(normal,Axis(entry.Point,home.Point))>0?1:-1;
            var site=new LotSite(street,entry.Distance,side,entry.Offset(side*FrontOffset(street)),0);
            var door=entry.Offset(side*(FrontOffset(street)+.32f));
            var footprint=new Paths64{Land.Path(BuildingCorners(home.Point,entry.Direction,
                lot.buildingWidth,lot.buildingDepth))};
            var drive=new Paths64{StripOutline(home.Point,DriveEdge(site,entry),3.4f,false)};
            displaced=Intersects(footprint,cut)||Intersects(drive,cut);
            if(displaced)return false;

            // A strip through a deep back yard can leave a separate piece.
            // Keep only the connected lot with the original home and driveway.
            // Released ground is available to either of the new block surveys.
            var pieces=Land.Parts(ClipType.Difference,claim.Shape,cut);
            // Intersections with an angled common fence can round a centimeter
            // outside the original title. Retry those cuts with a small inset.
            bool Outside(Paths64 part)=>
                Math.Abs(Clipper.Area(Clipper.Difference(part,claim.Shape,FillRule.NonZero)))>.5||
                OverlapWithClaim(part,Land.Bounds(part),claim);
            if(pieces.Exists(Outside))
            {
                var inner=Clipper.InflatePaths(claim.Shape,-3,JoinType.Miter,EndType.Polygon);
                pieces=Land.Parts(ClipType.Difference,inner,cut);
                pieces.RemoveAll(Outside);
            }
            foreach(var piece in pieces)
            {
                if(!Land.Contains(piece,home.Point)||!Land.Contains(piece,door)||
                    Land.Acres(piece)<.02||!Land.HasWorkingWidth(piece,3)||
                    Math.Abs(Clipper.Area(Clipper.Difference(footprint,piece,FillRule.NonZero)))>.5)continue;
                if(lot.ranchId!=0)
                {
                    var ranch=RanchCatalog.Get(lot.ranchId);
                    if(!ContainsHouse(piece,home.Point,entry.Direction,ranch))continue;
                    if(!GarageAccess(site,home.Point,ranch,piece,null,false)){displaced=true;continue;}
                }
                float frontage=Math.Min(lot.frontage,FrontageLength(site,lot.frontage,piece));
                if(frontage<5||piece.Count>12||piece.Exists(r=>r.Count is <3 or >260))continue;
                home.parcel=lot.WithBoundary(Land.Rings(piece),frontage);
                replacement=new Claim(home);
                return true;
            }
            return false;
        }

        bool BuildAcquired(Town town,RoadRequest request,Func<MapPoint,bool> wet,bool allowDemolition,
            out int opened,out Acquisition acquisition)
        {
            opened=0;
            if(!SurveyAcquisition(town,request,wet,allowDemolition,out _,out acquisition))return false;
            if(!acquisition.Changed)return map.Roads.Build(map,request,wet,out _,out opened);

            // The road builder still checks every occupied parcel. Stage only
            // the affected entries for its synchronous validation, restoring
            // them on failure without publishing or mutating homes or surveys.
            StageClaims(acquisition,true);
            bool built=false;
            try {built=map.Roads.Build(map,request,wet,out _,out opened);}
            finally {if(!built)StageClaims(acquisition,false);}
            if(built)CommitClaims(town,acquisition);
            return built;
        }

        void StageClaims(Acquisition acquisition,bool apply)
        {
            foreach(var (_,original,replacement) in acquisition.Changes)
            {
                var previous=apply?original:replacement;
                var next=apply?replacement:original;
                if(previous!=null)UnindexClaim(previous);
                if(next!=null)IndexClaim(next,false);
            }
        }

        void CommitClaims(Town town,Acquisition acquisition)
        {
            var area=acquisition.Changes[0].original.Bounds;
            foreach(var (index,original,replacement) in acquisition.Changes)
            {
                var box=original.Bounds;
                area=new FarmBounds(Math.Min(area.Left,box.Left),Math.Min(area.Bottom,box.Bottom),
                    Math.Max(area.Right,box.Right),Math.Max(area.Top,box.Top));
                if(replacement==null)continue;
                town.homes[index]=replacement.Home;
                town.Claims[index]=replacement;
            }
            if(acquisition.Removal>=0)town.RemoveBuilding(acquisition.Removal);
            UpdateAcquiredTitles(town,acquisition);
            // An old driveway can become vacant. Its street's occupied-slot
            // skip list is immutable until we drop that frontage survey.
            var samples=area.Samples;
            foreach(var path in map.Roads.PathsNear(area.Center,Math.Max(area.Width,area.Height)*.5+24))
                town.Frontage.Streets.Remove(path);
            InvalidateReview(samples);
            ParcelSurfaceChanged?.Invoke(area);
        }

        public sealed partial class Town
        {
            internal void RemoveBuilding(int index)
            {
                StreetHouseholds-=Units(homes[index].type);
                // Fill the gap from the tail to leave all other mesh slots intact.
                homes[index]=homes[^1];
                Claims[index]=Claims[^1];
                homes.RemoveAt(homes.Count-1);
                Claims.RemoveAt(Claims.Count-1);
                minX=maxX=Center.X;minZ=maxZ=Center.Z;
                foreach(var home in homes)Expand(home.Point);
                PhaseHousing=(-1,-1);
            }
        }

        static void NoteAcquisition(Town town,Acquisition acquisition)
        {
            if(acquisition?.Changed!=true)return;
            var decision=town.LastDecision;
            decision.trimmedLots=new int[acquisition.Trimmed];
            int i=0;
            foreach(var change in acquisition.Changes)
                if(change.replacement!=null)decision.trimmedLots[i++]=change.index;
            if(acquisition.Demolished>0)decision.demolishedLots=new[]{acquisition.Removal};
            string note=acquisition.Demolished>0?" · 1 building removed":"";
            if(acquisition.Trimmed>0)note+=acquisition.Trimmed==1?" · 1 lot trimmed":$" · {acquisition.Trimmed} lots trimmed";
            if((decision.reason?.Length??0)+note.Length<=128)decision.reason+=note;
            town.LastDecision=decision;
        }

        static bool ValidAcquisition(TownGrowthDecision decision)
        {
            int removed=decision.demolishedLots?.Length??0;
            int trimmed=decision.trimmedLots?.Length??0;
            if(removed==0&&trimmed==0)return true;
            if(decision.action!="Opened street"||decision.roadId<=0||decision.blockRoads is {Length:>0}||
                removed>1||trimmed+removed>MaxPropertyChanges)return false;
            int cleared=removed==0?-1:decision.demolishedLots[0];
            if(removed!=0&&cleared<0)return false;
            for(int i=0;i<trimmed;i++)
            {
                int index=decision.trimmedLots[i];
                if(index<0||index==cleared||i>0&&index<=decision.trimmedLots[i-1])return false;
            }
            return true;
        }

        void ReceiveAcquisition(Town town,TownGrowthDecision decision)
        {
            var cleared=decision.demolishedLots;
            var trimmed=decision.trimmedLots;
            if(cleared is not {Length:>0}&&trimmed is not {Length:>0})return;
            var road=map.Roads.Roads[decision.roadId];
            if(!CheckProperties(town,road,cleared is {Length:>0},out var acquisition)||
                acquisition.Trimmed!=(trimmed?.Length??0)||acquisition.Demolished!=(cleared?.Length??0)||
                acquisition.Demolished!=0&&cleared[0]!=acquisition.Removal)
                throw new ArgumentException("Inconsistent property acquisition.");
            int i=0;
            foreach(var change in acquisition.Changes)
                if(change.replacement!=null&&trimmed[i++]!=change.index)
                    throw new ArgumentException("Inconsistent property adjustment.");
            StageClaims(acquisition,true);
            CommitClaims(town,acquisition);
        }
    }
}
