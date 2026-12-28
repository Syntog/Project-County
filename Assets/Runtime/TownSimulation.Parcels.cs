using System;
using System.Collections.Generic;
using Clipper2Lib;
using UnityEngine;
using System.Threading;
using System.Threading.Tasks;

namespace ProjectCounty.Foundation
{
    [Serializable]
    public sealed class TownParcel
    {
        internal uint? LabBlock;
        public int LabTract,LabBuilt;
        public string template;
        public FarmRing[] boundary;
        public int roadId,stories;
        public int subdivisionId,lotId;
        internal TownParcel Assigned(int street,int project,int number)
        {
            var copy=(TownParcel)MemberwiseClone();
            copy.roadId=street;copy.subdivisionId=project;copy.lotId=number;
            return copy;
        }
        public int ranchId; // Zero keeps the procedural building, including older saves.
        public double accessX,accessZ;
        public float frontage,buildingWidth,buildingDepth;

        public MapPoint Access=>new(accessX,accessZ);

        internal TownParcel WithBoundary(FarmRing[] rings,float width)
        {
            var copy=(TownParcel)MemberwiseClone();
            copy.boundary=rings;
            copy.frontage=width;
            return copy;
        }

        internal TownParcel WithoutRanch()
        {
            // Town records and cached site surveys can still own the old parcel.
            var copy=(TownParcel)MemberwiseClone();
            copy.ranchId=0;
            return copy;
        }
    }

    public sealed partial class TownSimulation
    {
        const double ClaimBucket=96;
        const float ParcelClearance=.09f;
        readonly Dictionary<long,List<Claim>> parcelIndex=new();
        internal event Action<FarmBounds> ParcelSurfaceChanged;

        internal sealed class Claim
        {
            internal readonly Paths64 Shape;
            internal readonly FarmBounds Bounds;
            internal readonly FarmRing[] Boundary;
            internal readonly byte SurfaceVariant;
            internal readonly TownHome Home;
            internal readonly RuralProperty Rural;
            internal bool LabIndexed;
            internal Claim(TownHome home,RuralProperty rural=null)
            {
                Rural=rural;
                Home=home;Boundary=home.parcel?.boundary;
                Shape=Boundary is {Length:>0}?
                    FarmPlotGeometry.Paths(Boundary):
                    FarmPlotGeometry.Box(new FarmBounds(home.x-5,home.z-5,home.x+5,home.z+5));
                Bounds=FarmPlotGeometry.Bounds(Shape);
                uint seed=unchecked((uint)Math.Round(home.x*100)*73856093u^(uint)Math.Round(home.z*100)*19349663u);
                SurfaceVariant=(byte)(FarmPlotGeometry.Roll(seed)*6);
            }
        }

        internal readonly struct LotSite
        {
            public readonly RoadNetwork.Path Road;
            public readonly float Travel;
            public readonly int Side;
            public readonly MapPoint Edge;
            public readonly double Score;
            public readonly float Demand;
            public LotSite(RoadNetwork.Path road,float travel,int side,MapPoint edge,double score,float demand=0)
            {Road=road;Travel=travel;Side=side;Edge=edge;Score=score;Demand=demand;}
        }

        sealed class FrontageChoice
        {
            internal LotSite? Site;
            internal TownHome Home;
            internal double Cost=double.PositiveInfinity;
            internal bool Reserved;
            internal SurveyedLot Surveyed;
            internal BlockFrontages Enclosed;
        }

        // Survey a few genuinely independent alternatives to the lot about to
        // sell. Nearby driveway samples often describe the very same property.
        // This is a forecast, never a claim on the land or a new parcel plan.
        sealed class LotReserve
        {
            readonly Paths64 occupied;
            internal readonly int Target;
            internal int Count,Checked;
            internal bool Done=>Count>=Target||Checked>=64;

            internal LotReserve(TownHome first,int target)
            {
                occupied=FarmPlotGeometry.Paths(first.parcel.boundary);
                Target=target;
            }

            internal void Include(TownHome home)
            {
                var shape=FarmPlotGeometry.Paths(home.parcel.boundary);
                if(Intersects(shape,occupied))return;
                occupied.AddRange(shape);
                Count++;
            }
        }

        // An edge reserves only one side of a street between its two junctions.
        // The other side, tails beyond the junctions and dead ends inside a
        // block can still take ordinary roadside lots if they leave the plan intact.
        sealed class BlockFrontages
        {
            readonly Dictionary<(RoadNetwork.Path,int),List<(RoadBlocks.Edge edge,Block block)>> sides=new();
            internal readonly List<Block> Blocks=new();

            internal BlockFrontages(TownSimulation sim,Town town)
            {
                var limits=town.Limits;
                // A proposed settlement may still be waiting on its first household.
                if(!sim.CurrentBlocks||sim.map.Jurisdictions.Find(limits.Id)==null)return;
                var bounds=new FarmBounds(limits.minX,limits.minZ,limits.maxX,limits.maxZ);
                foreach(var block in sim.Blocks)
                {
                    if(!block.Ready||!block.Face.Box.Overlaps(bounds))continue;
                    Blocks.Add(block);
                    foreach(var edge in block.Face.Edges)
                    {
                        var key=(edge.Street,edge.Side);
                        if(!sides.TryGetValue(key,out var spans))sides.Add(key,spans=new());
                        spans.Add((edge,block));
                    }
                }
            }

            internal bool Covers(RoadNetwork.Path street,int side,float travel,bool infill=false)
            {
                if(sides.TryGetValue((street,side),out var spans))
                    foreach(var (edge,block) in spans)
                    {
                        // After the last planned lot sells, a corner or a gap
                        // between existing houses may still fit a street home.
                        // Keep the block closed to rural estates and extensions.
                        if(infill&&block.Ready&&block.Lots.Count==0)continue;
                        if(travel>=Math.Min(edge.From,edge.To)&&travel<=Math.Max(edge.From,edge.To))return true;
                    }
                return false;
            }

            internal bool Overlaps(TownParcel parcel)
            {
                if(Blocks.Count==0)return false;
                var shape=FarmPlotGeometry.Paths(parcel.boundary);
                var bounds=FarmPlotGeometry.Bounds(shape);
                foreach(var block in Blocks)
                {
                    if(!block.Ready||block.Lots.Count==0||!block.Face.Box.Overlaps(bounds)||
                        !Intersects(shape,block.Face.Land))continue;
                    foreach(var lot in block.Lots)
                        if(Intersects(shape,FarmPlotGeometry.Paths(lot.home.parcel.boundary)))return true;
                }
                return false;
            }
        }

        // Shortlist nearby, vacant lots first. Re-score only after checking the
        // live footprint. The cached geometry on the survey workers stays valid
        // if a distant road opens or demand grows between two reviews.
        const int HousingShortlist=8;
        // Infill within one compact block can beat a slightly closer,
        // isolated lot. Jobs and terrain still drive the wider search.
        const double NeighborBonus=90*90;
        static string UnsuitableSite(SiteSurvey survey)=>survey.Wet?"Wet housing site":
            survey.Grade>=25?"Housing site too steep":"Poor drainage at housing site";

        bool ConsiderHousing(FrontageChoice choice,LotSite site,TownHome home,int households,StreetReview report=null)
        {
            double cost=site.Score;
            if(map.IsProcedural)
            {
                var survey=map.Suitability.HousingAt(home.x,home.z,true);
                if(!survey.Buildable)
                {report?.RejectLot(site,"selection",UnsuitableSite(survey));return false;}
                // Automatic sites carry a signed job-access rank (1,000 units per
                // point of pull). Only manual sites use squared distance in metres.
                float demand=site.Demand>0?site.Demand*.01f:households/(households+64f);
                double travel=site.Demand>0?site.Score*(3.0/1000):Math.Sqrt(site.Score);
                cost=travel+3*(100-survey.HousingPriority(map.ConversionPolicy,demand));
            }
            if(map.ManualRoadsOnly&&home.parcel.subdivisionId==0&&households>=3&&
                AdjoinsHome(FarmPlotGeometry.Paths(home.parcel.boundary)))
                cost-=map.IsProcedural?26:NeighborBonus;
            if(cost<choice.Cost)
            {
                choice.Cost=cost;choice.Site=site;choice.Home=home;
            }
            return true;
        }

        internal sealed class FrontageInventory
        {
            internal readonly Dictionary<RoadNetwork.Path,StreetFrontage> Streets=new();
            internal readonly Dictionary<(int,float,int),PreparedLot> Ready=new();

            internal void Invalidate(TerrainMap.SampleArea area,bool newClaim=false)
            {
                if(Ready.Count==0)return;
                var remove=new List<(int,float,int)>();
                foreach(var pair in Ready)
                {
                    // A new neighbor can improve a valid proposal even when the
                    // two plots do not intersect. Only nearby proposals need refitting.
                    var bounds=newClaim?pair.Value.AdjustmentArea:pair.Value.SurveyArea;
                    if(bounds.MinX<=area.MaxX&&bounds.MaxX>=area.MinX&&bounds.MinZ<=area.MaxZ&&bounds.MaxZ>=area.MinZ)
                        remove.Add(pair.Key);
                }
                foreach(var key in remove)Ready.Remove(key);
            }

            internal void Reset(){Streets.Clear();Ready.Clear();}
        }

        internal sealed class StreetFrontage
        {
            internal readonly LotSite[] Sites;
            readonly int[] travelOrder;

            internal StreetFrontage(List<LotSite> sites)
            {
                sites.Sort(CompareSites);
                Sites=sites.ToArray();
                travelOrder=new int[Sites.Length];
                for(int i=0;i<Sites.Length;i++)travelOrder[i]=i;
                Array.Sort(travelOrder,(a,b)=>{
                    int order=Sites[a].Travel.CompareTo(Sites[b].Travel);
                    return order!=0?order:CompareSites(Sites[a],Sites[b]);
                });
            }

            // Walk out from the proposed driveway on both sides of the same road,
            // measuring distance along the centerline even where the road bends.
            internal IEnumerable<int> Around(float travel,float maximum)
            {
                int low=0,high=travelOrder.Length;
                while(low<high)
                {
                    int mid=low+(high-low)/2;
                    if(Sites[travelOrder[mid]].Travel<travel)low=mid+1;else high=mid;
                }
                int left=low-1,right=low;
                while(left>=0||right<travelOrder.Length)
                {
                    float before=left>=0?travel-Sites[travelOrder[left]].Travel:float.PositiveInfinity;
                    float after=right<travelOrder.Length?Sites[travelOrder[right]].Travel-travel:float.PositiveInfinity;
                    if(Mathf.Min(before,after)>maximum)yield break;
                    yield return before<=after?travelOrder[left--]:travelOrder[right++];
                }
            }
            // Successor links skip occupied sites even if an earlier candidate remains open.
            int[] successor;
            internal int Open(int index)
            {
                if(successor==null)return index;
                int start=index;
                while(index<Sites.Length&&successor[index]!=0)index=successor[index];
                while(start<index)
                {
                    int next=successor[start];successor[start]=index;start=next;
                }
                return index;
            }
            internal void Occupy(int index)
            {
                successor??=new int[Sites.Length];
                successor[index]=Open(index+1);
            }
        }

        internal sealed class PreparedLot
        {
            internal TerrainMap.SampleArea SurveyArea,AdjustmentArea;
            internal TownHome Home;
            internal bool Preferred,Gap;
            internal string Rejection;
        }

        // Snapshot only local, immutable polygon paths and junction distances. Workers never
        // read live farm/road collections, mutable terrain caches, water state or Unity objects.
        sealed class ParcelSurvey
        {
            internal bool ExactRow;
            internal void Include(Paths64 paths)
            {
                foreach(var ring in paths)blockers.Add((ring,Clipper.GetBounds(ring)));
            }
            readonly List<(Path64 ring,Rect64 bounds)> blockers=new();
            internal void Collect(FarmBounds area,Paths64 result)
            {
                double scale=FarmPlotGeometry.Units;
                foreach(var item in blockers)
                    if(item.bounds.left<=area.Right*scale&&item.bounds.right>=area.Left*scale&&
                        item.bounds.top<=area.Top*scale&&item.bounds.bottom>=area.Bottom*scale)result.Add(item.ring);
            }
            internal readonly List<float> Junctions=new();
            internal readonly TerrainMap.SampleArea Area;
            internal readonly RoadNetwork.Path Street;
            readonly MapPoint center;
            internal bool Covers(LotSite site)=>Street==site.Road&&DistanceSquared(center,site.Edge)<=64*64;

            internal ParcelSurvey(TownSimulation sim,LotSite site,float reach,Acquisition acquisition=null)
            {
                Street=site.Road;center=site.Edge;reach+=64;
                var box=new FarmBounds(site.Edge.X-reach,site.Edge.Z-reach,site.Edge.X+reach,site.Edge.Z+reach);
                Area=box.Samples;
                var shapes=new Paths64();
                sim.CollectSiteBlockers(box,shapes);
                acquisition?.Project(box,shapes);
                sim.map.Farms.CollectTownBlockers(box,shapes);
                foreach(var path in sim.map.Roads.PathsNear(site.Edge,reach+35))
                    shapes.AddRange(FarmPlotGeometry.Road(path));
                if(site.Road.Road.id==0)shapes.AddRange(FarmPlotGeometry.Road(site.Road));
                Include(shapes);
                foreach(var node in site.Road.Junctions)
                    if(node.Roads.TryGetValue(site.Road,out float distance))Junctions.Add(distance);
            }
        }

        static int CompareSites(LotSite a,LotSite b)
        {
            int order=a.Score.CompareTo(b.Score);
            if(order==0)order=a.Road.Road.id.CompareTo(b.Road.Road.id);
            if(order==0)order=a.Travel.CompareTo(b.Travel);
            return order!=0?order:a.Side.CompareTo(b.Side);
        }

        static IEnumerable<byte> Survey<T>(GrowthReview work,Func<CancellationToken,T> plan,Action<T> accept)
        {
            if(!work.Background){accept(plan(CancellationToken.None));yield break;}
            work.Cancellation??=new CancellationTokenSource();
            var token=work.Cancellation.Token;
            var task=Task.Factory.StartNew(()=>plan(token),token,TaskCreationOptions.DenyChildAttach,SurveyWorkers);
            work.Waiting=task;
            while(!task.IsCompleted)yield return 0;
            work.Waiting=null;
            accept(task.GetAwaiter().GetResult());
        }

        IEnumerable<byte> FindFrontage(GrowthReview work,List<RoadNetwork.Path> streets,Func<MapPoint,bool> wet,
            FrontageChoice choice,LotReserve reserve=null)
        {
            var town=work.Town;
            bool surveyed=town.Development.available>0&&!town.policy.awaitingDevelopment;
            if(!surveyed)
            {
                foreach(var step in OrdinaryFrontage(work,streets,wet,choice,reserve))yield return step;
                yield break;
            }
            if(reserve!=null)
            {
                foreach(var step in FindSurveyedLot(work,choice,wet,reserve))yield return step;
                if(!reserve.Done)
                    foreach(var step in OrdinaryFrontage(work,streets,wet,choice,reserve))yield return step;
                yield break;
            }
            // Prefer a contiguous extension on either kind of frontage.
            // A new street gets a first sale even when infill is abundant.
            // When the remaining jobs can already be housed on surveyed
            // streets, offer those titles first. Keep ordinary infill as a
            // fallback for locations outside the employer's catchment.
            int open=town.Development.available;
            bool sell=town.EconomicGrowth&&(open>=6||open*2>=Unmet(town));
            bool infill=!sell&&open>2&&town.LastDecision.review%2==0;
            var first=infill?OrdinaryFrontage(work,streets,wet,choice,null):FindSurveyedLot(work,choice,wet,null);
            foreach(var step in first)yield return step;
            if(choice.Site.HasValue&&(sell||AdjoinsHome(FarmPlotGeometry.Paths(choice.Home.parcel.boundary))||
                choice.Surveyed!=null&&town.LastDecision.review%3==1))yield break;
            var other=new FrontageChoice();
            var second=infill?FindSurveyedLot(work,other,wet,null):OrdinaryFrontage(work,streets,wet,other,null);
            foreach(var step in second)yield return step;
            if(other.Site.HasValue&&(!choice.Site.HasValue||AdjoinsHome(FarmPlotGeometry.Paths(other.Home.parcel.boundary))))
            {
                choice.Site=other.Site;choice.Home=other.Home;choice.Enclosed=other.Enclosed;
                choice.Reserved=other.Reserved;choice.Surveyed=other.Surveyed;
                choice.Cost=other.Cost;
            }
        }

        IEnumerable<byte> OrdinaryFrontage(GrowthReview work,List<RoadNetwork.Path> streets,Func<MapPoint,bool> wet,
            FrontageChoice choice,LotReserve reserve)
        {
            var town=work.Town;
            if(map.ManualRoadsOnly&&reserve==null)
            {
                foreach(byte step in PlannedFrontage(work,wet,choice))yield return step;
                if(choice.Site.HasValue){choice.Reserved=true;yield break;}
                if(!CurrentBlocks)yield break;
                choice.Enclosed=new BlockFrontages(this,town);
            }
            // Exhaust the ordinary street inventory before reopening the
            // remaining edges of finished blocks under sustained pressure.
            bool infillGaps=town.policy.pressure>0||StrongDemand(town);
            var inventory=town.Frontage;
            // A constrained infill trial is separate from a subdivision lot.
            // Never sell a smaller title on the same surveyed street.
            var planned=new HashSet<int>();
            foreach(var project in town.Development.subdivisions)
                if(project.Built)foreach(var line in project.streets)planned.Add(line.builtId);
            var missing=streets.FindAll(path=>!inventory.Streets.ContainsKey(path));
            if(missing.Count>0)
            {
                float step=FrontageStep();
                var employers=town.Employers;
                foreach(byte slice in Survey(work,token=>{
                    var result=new List<StreetFrontage>();
                    foreach(var path in missing)
                    {
                        token.ThrowIfCancellationRequested();
                        var sites=new List<LotSite>(SurveyStreet(path,town.Limits,town.Center,town.LayoutSeed,step,
                            employers:employers,automatic:town.EconomicGrowth));
                        result.Add(new StreetFrontage(sites));
                    }
                    return result;
                },result=>{
                    for(int i=0;i<missing.Count;i++)inventory.Streets[missing[i]]=result[i];
                }))yield return slice;
            }

            var lists=streets.ConvertAll(path=>inventory.Streets[path]);
            int[] cursors=lists.ConvertAll(list=>list.Open(0)).ToArray();
            // Give a nearby player extension a chance before a growing supply
            // of more central frontage pushes it out of the search indefinitely.
            // Once it serves a home, ordinary distance scoring applies again.
            HashSet<int> unused=null;
            if(!town.Automatic&&town.roads.Count>0&&town.LastDecision.review%12==5)
            {
                unused=new HashSet<int>();
                foreach(var path in streets)
                    if(!path.Road.generated&&path.Road.id>town.roads[0])unused.Add(path.Road.id);
                unused.ExceptWith(town.roads);
                foreach(var home in town.Homes)unused.Remove(home.parcel?.roadId??0);
            }
            // Project priority is applied to actual surveyed lots above.
            // Other frontage on the same street is ordinary infill.
            bool Prefer(LotSite candidate,LotSite current)
            {
                if(unused is {Count:>0})
                {
                    bool NewFrontage(LotSite s)=>unused.Contains(s.Road.Road.id)&&DistanceSquared(town.Center,s.Edge)<=250*250;
                    bool first=NewFrontage(candidate);
                    if(first!=NewFrontage(current))return first;
                }
                return CompareSites(candidate,current)<0;
            }
            var visited=new HashSet<(int,float,int)>();
            var batch=new List<LotSite>(HousingShortlist);
            float reach=SurveyReach();
            int scanned=0;
            FrontageChoice detached=null;
            int lookAhead=0;
            while(true)
            {
                int best=-1;
                for(int i=0;i<lists.Count;i++)
                    if(cursors[i]<lists[i].Sites.Length&&(best<0||
                        Prefer(lists[i].Sites[cursors[i]],lists[best].Sites[cursors[best]])))best=i;
                if(best<0||detached!=null&&++lookAhead>=HousingShortlist*2)
                {
                    if(detached!=null)
                    {
                        choice.Site=detached.Site;choice.Home=detached.Home;choice.Cost=detached.Cost;
                    }
                    yield break;
                }
                var street=lists[best];
                int index=cursors[best];
                cursors[best]=street.Open(index+1);
                var anchor=street.Sites[index];
                if(++scanned%24==0)yield return 0;
                if(visited.Contains(Key(anchor))||Unavailable(anchor))continue;
                if(BlockedDriveway(anchor)){street.Occupy(index);inventory.Ready.Remove(Key(anchor));continue;}

                var range=DrivewayRange(town.Limits.SettlementPhase(anchor.Edge));
                // A fully sized lot anywhere in the window wins. Only keep a
                // modestly smaller alternative in the initial search distance.
                var fallback=new FrontageChoice();
                foreach(int neighbor in map.ManualRoadsOnly||map.IsProcedural?street.Around(anchor.Travel,range.y):new[]{index})
                {
                    var site=street.Sites[neighbor];
                    if(++scanned%24==0)yield return 0;
                    if(Mathf.Abs(site.Travel-anchor.Travel)<=range.x)visited.Add(Key(site));
                    if(street.Open(neighbor)!=neighbor||Unavailable(site))continue;
                    if(BlockedDriveway(site)){street.Occupy(neighbor);inventory.Ready.Remove(Key(site));continue;}
                    batch.Add(site);
                    if(batch.Count<HousingShortlist)continue;
                    foreach(byte step in EvaluateBatch())yield return step;
                    if(reserve?.Done==true)yield break;
                    if(choice.Site.HasValue)break;
                }
                if(batch.Count>0)
                {
                    foreach(byte step in EvaluateBatch())yield return step;
                    if(reserve?.Done==true)yield break;
                }
                if(choice.Site.HasValue)
                {
                    if(!map.ManualRoadsOnly||AdjoinsHome(FarmPlotGeometry.Paths(choice.Home.parcel.boundary))||
                        unused?.Contains(choice.Site.Value.Road.Road.id)==true)yield break;
                    // A new detached row can wait a few more driveway probes
                    // while a nearby gap in an existing row is considered.
                    if(detached==null||choice.Cost<detached.Cost)
                        detached=new FrontageChoice{Site=choice.Site,Home=choice.Home,Cost=choice.Cost};
                    choice.Site=null;choice.Home=default;choice.Cost=double.PositiveInfinity;
                    continue;
                }
                if(fallback.Site is LotSite nearby&&detached==null)
                {
                    if(ValidatePrepared(nearby,fallback.Home,wet,out var rejection))
                    {choice.Site=nearby;choice.Home=fallback.Home;yield break;}
                    work.Report.RejectLot(nearby,"fallback",rejection);
                }

                IEnumerable<byte> EvaluateBatch()
                {
                    // Keep synchronous procedural replays on the same cached
                    // survey and live validation path as a running game.
                    if(work.Background||map.IsProcedural)
                    {
                        ParcelSurvey local=null;
                        var missingLots=new List<(LotSite site,ParcelSurvey survey)>();
                        foreach(var site in batch)
                        {
                            if(inventory.Ready.ContainsKey(Key(site)))continue;
                            if(local==null||!local.Covers(site))
                            {local=new ParcelSurvey(this,site,reach);yield return 0;}
                            missingLots.Add((site,local));
                        }
                        if(missingLots.Count>0)
                            foreach(byte step in Survey(work,token=>{
                                var lots=new PreparedLot[missingLots.Count];
                                for(int i=0;i<lots.Length;i++)
                                {
                                    token.ThrowIfCancellationRequested();
                                    var item=missingLots[i];
                                    bool fitted=FitHome(item.site,town.Limits,null,null,out var home,out bool preferred,out var why,item.survey);
                                    bool gap=!fitted&&map.ManualRoadsOnly&&!planned.Contains(item.site.Road.Road.id)&&
                                        FitHome(item.site,town.Limits,null,null,out home,out preferred,out _,item.survey,gap:true);
                                    var adjustment=home.parcel==null?default:
                                        FarmPlotGeometry.Bounds(FarmPlotGeometry.Paths(home.parcel.boundary)).Expanded(MaxAdjustment+2).Samples;
                                    lots[i]=new PreparedLot{Home=home,Preferred=preferred,Gap=gap,Rejection=why,
                                        SurveyArea=item.survey.Area,AdjustmentArea=adjustment};
                                }
                                return lots;
                            },lots=>{
                                for(int i=0;i<lots.Length;i++)inventory.Ready[Key(missingLots[i].site)]=lots[i];
                            }))yield return step;
                    }

                    foreach(var site in batch)
                    {
                        if(reserve!=null)
                        {
                            if(reserve.Done)yield break;
                            reserve.Checked++;
                        }
                        yield return 0;
                        TownHome home;bool preferred;
                        string reason;
                        if(inventory.Ready.TryGetValue(Key(site),out var prepared))
                        {
                            home=prepared.Home;preferred=prepared.Preferred;
                            if(prepared.Gap&&(!infillGaps||planned.Contains(site.Road.Road.id)||
                                !AdjoinsHome(FarmPlotGeometry.Paths(home.parcel.boundary))))continue;
                            if(home.parcel==null)
                            {work.Report.RejectLot(site,"survey",prepared.Rejection);continue;}
                            if(!ValidatePrepared(site,home,wet,out reason))
                            {
                                work.Report.RejectLot(site,"cached lot",reason);
                                // A live refit can choose a different footprint. It
                                // must pass the same checks as a cached proposal.
                                if(!FitHome(site,town.Limits,wet,null,out home,out preferred,out reason)||
                                    !ValidatePrepared(site,home,wet,out reason))
                                {work.Report.RejectLot(site,"refit",reason);continue;}
                            }
                        }
                        else
                        {
                            bool fit=FitHome(site,town.Limits,wet,null,out home,out preferred,out reason);
                            if(!fit&&map.ManualRoadsOnly&&infillGaps&&!planned.Contains(site.Road.Road.id))
                                fit=FitHome(site,town.Limits,wet,null,out home,out preferred,out reason,gap:true)&&
                                    AdjoinsHome(FarmPlotGeometry.Paths(home.parcel.boundary));
                            if(!fit||!ValidatePrepared(site,home,wet,out reason))
                            {work.Report.RejectLot(site,"selection",reason);continue;}
                        }
                        if(town.InConstruction(home.Point))
                        {work.Report.RejectLot(site,"selection","Subdivision streets not open");continue;}
                        if(choice.Enclosed?.Covers(site.Road,site.Side,site.Travel)==true&&
                            !AdjoinsHome(FarmPlotGeometry.Paths(home.parcel.boundary)))continue;
                        if(choice.Enclosed?.Overlaps(home.parcel)==true)
                        {work.Report.RejectLot(site,"selection","Overlaps a planned block lot");continue;}
                        if(reserve!=null)
                        {
                            if(!preferred&&Mathf.Abs(site.Travel-anchor.Travel)>range.x)continue;
                            if(map.IsProcedural)
                            {
                                var land=map.Suitability.HousingAt(home.x,home.z);
                                if(!land.Buildable)
                                {work.Report.RejectLot(site,"reserve",UnsuitableSite(land));continue;}
                            }
                            reserve.Include(home);
                            continue;
                        }
                        if(preferred||map.ManualRoadsOnly&&AdjoinsHome(FarmPlotGeometry.Paths(home.parcel.boundary)))
                        {
                            ConsiderHousing(choice,site,home,town.Homes.Count,work.Report);
                            if(!map.ManualRoadsOnly&&!map.IsProcedural)yield break;
                        }
                        else if(Mathf.Abs(site.Travel-anchor.Travel)<=range.x&&(!fallback.Site.HasValue||map.IsProcedural))
                            ConsiderHousing(fallback,site,home,town.Homes.Count,work.Report);
                    }
                    batch.Clear();
                }
            }

            // A submerged access point cannot serve a new dwelling. Do not mark
            // it permanently occupied, since water can recede between reviews.
            bool Unavailable(LotSite site)=>work.Skipped(site)||wet?.Invoke(site.Edge)==true||
                choice.Enclosed?.Covers(site.Road,site.Side,site.Travel,infillGaps)==true||
                inventory.Ready.TryGetValue(Key(site),out var lot)&&(lot.Home.parcel==null||lot.Gap&&!infillGaps);

            bool BlockedDriveway(LotSite site)
            {
                if(OwnsPoint(site.Edge))return true;
                // Older parcels can start behind the current road setback and still
                // occupy the approach between a new house and the pavement.
                return map.ManualRoadsOnly&&OwnsPoint(site.Road.At(site.Travel)
                    .Offset(site.Side*(FrontOffset(site.Road)+6)));
            }

            static (int,float,int) Key(LotSite site)=>(site.Road.Road.id,site.Travel,site.Side);
        }

        // Smoothstep keeps the transition gentle at the center and at the boundary.
        static Vector2 DrivewayRange(float phase)
        {
            float blend=Mathf.SmoothStep(0,1,phase);
            return new Vector2(Mathf.Lerp(25,1000,blend),Mathf.Lerp(100,2000,blend))*.3048f;
        }

        bool DryHome(MapPoint place,RoadNetwork.Station entry,float halfRoad,float width,float depth,Func<MapPoint,bool> wet)=>
            DryHome(place,entry,halfRoad,width,depth,wet,out _);

        bool DryHome(MapPoint place,RoadNetwork.Station entry,float halfRoad,float width,float depth,
            Func<MapPoint,bool> wet,out string reason)
        {
            if(!map.Suitability.CanBuild(place,entry.Direction,width,depth,wet))
            {reason="Unsuitable building pad";return false;}
            if(!LandAccess.ClearDriveway(map,place,entry.Point,halfRoad,wet))
            {reason="No clear driveway to street";return false;}
            reason=null;
            return true;
        }

        bool ValidatePrepared(LotSite site,TownHome home,Func<MapPoint,bool> wet,Acquisition acquisition=null)=>
            ValidatePrepared(site,home,wet,out _,acquisition);

        bool ValidatePrepared(LotSite site,TownHome home,Func<MapPoint,bool> wet,out string reason,Acquisition acquisition=null)
        {
            var ground=map.GroundHeight(home.Point);
            if(!Dry(home.Point,wet)){reason="Building center off dry land";return false;}
            var entry=site.Road.At(site.Travel);
            if(DriveCrossesReservation(home.Point,DriveEdge(site,entry),3.4f))
            {reason="Driveway crosses a reserved street";return false;}
            if(PadReserved(home.Point,entry,home.parcel.buildingWidth,home.parcel.buildingDepth))
            {reason="Building pad overlaps a reserved street";return false;}
            if(map.IsProcedural&&!DryHome(home.Point,entry,site.Road.Profile.HalfWidth,
                home.parcel.buildingWidth,home.parcel.buildingDepth,wet,out reason))return false;
            foreach(var corner in BuildingCorners(home.Point,entry.Direction,home.parcel.buildingWidth,home.parcel.buildingDepth))
            {
                if(!Dry(corner.Point,wet)){reason="Building corner off dry land";return false;}
                if(Mathf.Abs(map.GroundHeight(corner.Point)-ground)>3)
                {reason="Building corner elevation differs by over 3 m";return false;}
            }
            var shape=FarmPlotGeometry.Paths(home.parcel.boundary);
            if(home.parcel.ranchId!=0&&!GarageAccess(site,home.Point,RanchCatalog.Get(home.parcel.ranchId),
                shape,wet,true)){reason="Garage access blocked";return false;}
            if(!CheckParcelBoundary(shape,out reason,acquisition,home.parcel))return false;
            if(!DryParcel(shape,ground,wet)){reason="Parcel crosses water or excessive grade";return false;}
            return true;
        }

        // Local +Z points at the road. Local +X runs against road travel on
        // the left bank. Allow for the full garage opening on curved frontages.
        bool GarageAccess(LotSite site,MapPoint center,RanchSpec ranch,Paths64 piece,Func<MapPoint,bool> wet,bool live)
        {
            if(ranch.DriveWidth<=0)return true;
            var road=site.Road;
            var axis=road.At(site.Travel).Direction;
            var forward=new Vector2(axis.y,-axis.x)*site.Side;
            var apron=Move(center,forward,ranch.DriveZ);
            var approach=new FarmVertex[4];
            for(int i=-1;i<=1;i++)
            {
                float along=-site.Side*(ranch.DriveX+i*ranch.DriveWidth*.5f);
                float travel=site.Travel+along;
                if(travel<0||travel>road.Length)return false;
                var start=Move(apron,axis,along);
                var entry=road.At(travel);
                if(live&&i==0&&DriveCrossesReservation(start,DriveEdge(site,entry),ranch.DriveWidth))return false;
                if(live&&!LandAccess.ClearDriveway(map,start,entry.Point,road.Profile.HalfWidth,wet))return false;
                if(i==0)continue;
                approach[i<0?0:1]=new FarmVertex(start);
                approach[i<0?3:2]=new FarmVertex(entry.Offset(site.Side*(FrontOffset(road)+.32f)));
            }
            var path=new Paths64{FarmPlotGeometry.Path(approach)};
            return Math.Abs(Clipper.Area(Clipper.Difference(path,piece,FillRule.NonZero)))<=.5;
        }

        static float SurveyReach()
        {
            var lots=TownGrowthRules.Current.parcel_templates;
            float reach=0;
            foreach(float acres in lots.country_home.reference_acres)
                reach=Mathf.Max(reach,Mathf.Sqrt(acres*4046.8564f*1.6f)*1.32f);
            // Cover the configured frontage and depth, including a curved frontage.
            foreach(var template in new[]{lots.urban_infill,lots.compact_detached,lots.standard_detached,
                lots.detached_deep_yard,lots.suburban_yard,lots.edge_of_town,lots.outskirts_house})
                reach=Mathf.Max(reach,template.frontage_m*.5f+template.depth_m);
            return reach+24+MaxAdjustment*2;
        }

        IEnumerable<byte> PreviewStreetLots(GrowthReview work,RoadNetwork.Path street,Func<MapPoint,bool> wet,
            int limit,List<TownHome> lots,Acquisition acquisition=null)
        {
            var town=work.Town;
            if(acquisition?.Changed==true)
            {
                // A proposed division may create new frontage inside a former
                // rear yard. Fit against the future parcels one site at a time.
                ParcelSurvey projected=null;
                foreach(var site in SurveyStreet(street,town.Limits,town.Center,town.LayoutSeed,FrontageStep()))
                {
                    if(work.Invalidated||!acquisition.Current(town)){lots.Clear();yield break;}
                    projected??=new ParcelSurvey(this,site,SurveyReach()+street.Length,acquisition);
                    if(FitHome(site,town.Limits,null,lots,out var proposed,projected)&&
                        CanServe(site,proposed))lots.Add(proposed);
                    if(lots.Count>=limit)yield break;
                    yield return 0;
                }
                if(work.Invalidated||!acquisition.Current(town))lots.Clear();
                yield break;
            }
            var candidates=LotSites(street,town.Limits,town.Center,town.LayoutSeed);
            if(work.Background)
            {
                var sites=new List<LotSite>(candidates);
                if(sites.Count==0)yield break;
                var survey=new ParcelSurvey(this,sites[0],SurveyReach()+street.Length);
                var proposedSites=new List<LotSite>(limit);
                foreach(var slice in Survey(work,token=>{
                    var homes=new List<TownHome>(limit);
                    foreach(var site in sites)
                    {
                        token.ThrowIfCancellationRequested();
                        if(!FitHome(site,town.Limits,null,homes,out var home,survey))continue;
                        proposedSites.Add(site);homes.Add(home);
                        if(homes.Count==limit)break;
                    }
                    return homes;
                },result=>lots.AddRange(result)))yield return slice;
                bool dry=true;
                for(int i=0;i<lots.Count;i++)
                    if(!CanServe(proposedSites[i],lots[i])){dry=false;break;}
                if(dry)yield break;
                // Flooding or grade constraints may allow a smaller fit on this street.
                lots.Clear();
            }
            foreach(var site in candidates)
            {
                if(FitHome(site,town.Limits,wet,lots,out var home)&&CanServe(site,home))lots.Add(home);
                if(lots.Count>=limit)yield break;
                yield return 0;
            }

            bool CanServe(LotSite site,TownHome home)
            {
                if(!ValidatePrepared(site,home,wet,out string problem,acquisition))
                {work.Report.RejectLot(site,"street preview",problem);return false;}
                if(!map.IsProcedural)return true;
                var land=map.Suitability.HousingAt(home.x,home.z);
                if(land.Buildable)return true;
                work.Report.RejectLot(site,"street preview",UnsuitableSite(land));
                return false;
            }
        }

        internal static bool HasFrontage(RoadNetwork.Path path)=>!path.Structured&&!path.Road.farmConnector&&
            path.Road.type is not (RoadType.Interstate or RoadType.RegionalHighway or RoadType.DividedHighway);

        IEnumerable<LotSite> LotSites(RoadNetwork.Path path,JurisdictionMap.Area limits,MapPoint center,uint seed,
            double radius=double.PositiveInfinity)
        {
            if(!HasFrontage(path))yield break;
            foreach(var site in SurveyStreet(path,limits,center,seed,FrontageStep(),radius))
                if(!OwnsPoint(site.Edge))yield return site;
        }

        float FrontageStep()
        {
            var rules=TownGrowthRules.Current;
            float step=rules.tuning.version_one.frontage_search_step_m;
            // A sample interval wider than the side adjustment can strand strips
            // of land between compact houses on opposite ends of the interval.
            return map.ManualRoadsOnly?Math.Min(step,rules.parcel_templates.compact_detached.frontage_m*.25f):step;
        }

        static IEnumerable<LotSite> SurveyStreet(RoadNetwork.Path path,JurisdictionMap.Area limits,MapPoint center,
            uint seed,float step,double radius=double.PositiveInfinity,Employer[] employers=null,bool automatic=false)
        {
            float first=8+step*FarmPlotGeometry.Roll(seed^(uint)path.Road.id)*.6f;
            double left=Math.Max(center.X-radius,limits.minX),right=Math.Min(center.X+radius,limits.maxX);
            double bottom=Math.Max(center.Z-radius,limits.minZ),top=Math.Min(center.Z+radius,limits.maxZ);
            int next=0;
            for(int i=1;i<path.Stations.Length;i++)
            {
                var a=path.Stations[i-1];var b=path.Stations[i];
                if(Math.Max(a.Point.X,b.Point.X)<left||Math.Min(a.Point.X,b.Point.X)>right||
                    Math.Max(a.Point.Z,b.Point.Z)<bottom||Math.Min(a.Point.Z,b.Point.Z)>top)continue;
                next=Math.Max(next,(int)Math.Ceiling((a.Distance-first)/step));
                for(;first+next*step<=b.Distance;next++)
                {
                    float travel=first+next*step;
                    if(travel>=path.Length-7)yield break;
                    var at=path.At(travel);
                    if(!limits.Contains(at.Point))continue;
                    foreach(int side in LotSides)
                    {
                        var edge=at.Offset(side*FrontOffset(path));
                        double score=DistanceSquared(center,edge)+FarmPlotGeometry.Roll(seed^(uint)(travel*233+side))*3;
                        double pull=employers==null?0:Appeal(employers,edge,path.Road.id);
                        if(automatic&&pull<1)continue;
                        // Rank actual road frontage by job access, then distance to the settlement core.
                        if(automatic)score=score*.001-pull*1000;
                        else if(pull>0)
                        {
                            foreach(var employer in employers)
                                if(employer.Households>=8&&employer.Network.Contains(path.Road.id)&&employer.Influence(edge)>=1)
                                    score=Math.Min(score,DistanceSquared(employer.Point,edge)+55*55);
                            score/=1+pull*.1;
                        }
                        yield return new LotSite(path,travel,side,edge,score,automatic?(float)pull:0);
                    }
                }
            }
        }

        static readonly int[] LotSides={-1,1};
        static float FrontOffset(RoadNetwork.Path path)=>path.LandHalfWidth+(path.Profile.Ditches?2.5f:1)+ParcelClearance;

        // The approach crosses its own future verge on a staged road. Test the
        // private section against reservations, and the full driveway against
        // slope and water at the actual paved edge in DryHome and GarageAccess.
        static MapPoint DriveEdge(LotSite site,RoadNetwork.Station entry)=>
            entry.Offset(site.Side*(site.Road.LandHalfWidth+1.06f));

        internal bool OwnsPoint(MapPoint edge)
        {
            long key=ClaimKey((int)(edge.X/ClaimBucket),(int)(edge.Z/ClaimBucket));
            if(!parcelIndex.TryGetValue(key,out var claims))return false;
            foreach(var claim in claims)
                if(claim.Bounds.Contains(edge)&&FarmPlotGeometry.Contains(claim.Shape,edge))return true;
            return false;
        }

        // Ordered by lot area. Infill is reserved for constrained frontage.
        static readonly string[] ParcelSizes={"urban_infill","compact_detached","standard_detached",
            "detached_deep_yard","suburban_yard","edge_of_town","outskirts_house","country_home"};

        bool FitHome(LotSite site,JurisdictionMap.Area limits,Func<MapPoint,bool> wet,
            List<TownHome> pending,out TownHome home,ParcelSurvey survey=null)=>
            FitHome(site,limits,wet,pending,out home,out _,survey);

        bool FitHome(LotSite site,JurisdictionMap.Area limits,Func<MapPoint,bool> wet,
            List<TownHome> pending,out TownHome home,out bool preferred,ParcelSurvey survey=null)=>
            FitHome(site,limits,wet,pending,out home,out preferred,out _,survey);

        // Report the final size tried. Literal reasons are safe to carry back
        // from a worker with the geometry, without allocating a string per site.
        bool FitHome(LotSite site,JurisdictionMap.Area limits,Func<MapPoint,bool> wet,
            List<TownHome> pending,out TownHome home,out bool preferred,out string reason,ParcelSurvey survey=null,bool gap=false)
        {
            preferred=false;
            home=default;
            if(!limits.Contains(site.Edge)){reason="Street frontage outside city";return false;}
            var rules=TownGrowthRules.Current;
            var lots=rules.parcel_templates;
            uint seed=SiteSeed(site.Edge);
            float phase=limits.SettlementPhase(site.Edge);
            float rank=Mathf.Clamp(1+6*phase+(FarmPlotGeometry.Roll(seed)-.5f)*.6f,1,7);
            int low=Mathf.FloorToInt(rank),high=Mathf.CeilToInt(rank);
            var lower=Dimensions(low);
            var upper=Dimensions(high);
            // Blend frontage and depth independently, so crossing a phase cannot suddenly
            // double a lot. The nearest research template supplies the house footprint.
            var baseline=Vector2.Lerp(lower,upper,rank-low);
            int templateIndex=Mathf.RoundToInt(rank);
            // A remaining gap beside a built property can take the next
            // smaller standard home, with its full frontage and all setbacks.
            // This option is offered only once normal lots are in short supply.
            if(gap)
            {
                reason="Too small for an adjacent infill site";
                int next=templateIndex-1;
                return next>=1&&TrySize(next,Dimensions(next),.90f,.90f,out home,out reason);
            }
            // The legacy automatic street planner uses its original template ladder.
            if(!map.ManualRoadsOnly)
            {
                preferred=true;
                float minFit=rules.tuning.version_one.minimum_template_fit_fraction;
                if(TrySize(templateIndex,baseline,minFit,.44f,out home,out reason))return true;
                for(int i=Mathf.CeilToInt(rank)-1;i>=0;i--)
                    if(TrySize(i,Dimensions(i),minFit,.44f,out home,out reason))return true;
                return false;
            }
            if(TrySize(templateIndex,baseline,.90f,.90f,out home,out reason)){preferred=true;return true;}
            // Modest constrained sites keep at least 72.9% of target area and
            // must have usable access across at least 81% of the target frontage.
            return TrySize(templateIndex,baseline*.90f,.90f,.90f,out home,out reason);

            TownGrowthRules.Template Template(int index)=>index switch{
                0=>lots.urban_infill,1=>lots.compact_detached,2=>lots.standard_detached,
                3=>lots.detached_deep_yard,4=>lots.suburban_yard,5=>lots.edge_of_town,
                6=>lots.outskirts_house,_=>lots.country_home
            };

            Vector2 Dimensions(int index)
            {
                var template=Template(index);
                if(index!=7)return new Vector2(template.frontage_m,template.depth_m);
                var sizes=template.reference_acres;
                float acres=sizes[(int)(FarmPlotGeometry.Roll(seed^0x85ebca6bu)*sizes.Length)];
                float depth=Mathf.Sqrt(acres*4046.8564f*1.6f);
                return new Vector2(depth/1.6f,depth);
            }

            bool TrySize(int index,Vector2 size,float minArea,float minFront,out TownHome result,out string failure)
            {
                var template=Template(index);
                float footprint=template.footprint_m2>0?template.footprint_m2:lots.standard_detached.footprint_m2;
                int stories=template.stories>0?template.stories:lots.standard_detached.stories;
                return FitParcel(site,limits,ParcelSizes[index],size.x,size.y,footprint,stories,
                    minArea,minFront,wet,pending,out result,survey,out failure);
            }
        }

        const float MaxAdjustment=12;

        // Find the first fence or road edge crossed by a short line measured
        // from inside the proposed lot. Offsets are relative to the nominal edge.
        static float? EdgeOffset(Paths64 blockers,MapPoint point,Vector2 direction,float tolerance)
        {
            double nearest=double.PositiveInfinity;
            double x=point.X*FarmPlotGeometry.Units,z=point.Z*FarmPlotGeometry.Units;
            double reach=tolerance*FarmPlotGeometry.Units;
            foreach(var path in blockers)
            {
                for(int i=0,j=path.Count-1;i<path.Count;j=i++)
                {
                    var a=path[j];var b=path[i];
                    if(Math.Min(a.X,b.X)>x+reach||Math.Max(a.X,b.X)<x-reach||
                        Math.Min(a.Y,b.Y)>z+reach||Math.Max(a.Y,b.Y)<z-reach)continue;
                    double dx=b.X-a.X,dz=b.Y-a.Y;
                    double cross=direction.x*dz-direction.y*dx;
                    if(Math.Abs(cross)<.0001)continue;
                    double t=((a.X-x)*direction.y-(a.Y-z)*direction.x)/cross;
                    if(t<0||t>1)continue;
                    double distance=((a.X-x)*dz-(a.Y-z)*dx)/cross;
                    if(distance>=-reach&&distance<=reach)nearest=Math.Min(nearest,distance);
                }
            }
            return double.IsInfinity(nearest)?null:(float)(nearest/FarmPlotGeometry.Units);
        }

        static FarmVertex[] LotOutline(LotSite site,float start,float end,float frontage,float depth,
            Paths64 blockers,bool adjust)
        {
            var road=site.Road;
            float outward=site.Side*FrontOffset(road);
            // Small urban lots can otherwise leave a strip only a few
            // metres wide at the junction between two pre-existing rows.
            float sideReach=Math.Min(MaxAdjustment,Math.Max(6,frontage*.30f));
            float rearReach=Math.Min(MaxAdjustment,depth*.20f);
            var left=Side(start,-1);
            var right=Side(end,1);
            if(right.travel-left.travel<frontage*.80f)return null;
            int sections=adjust||road.Road.curved?Math.Max(1,(int)Math.Ceiling((right.travel-left.travel)/7)):1;
            var ring=new FarmVertex[(sections+1)*2];
            var axis=road.At(site.Travel).Direction;
            MapPoint previous=default;
            for(int i=0;i<=sections;i++)
            {
                float t=i/(float)sections;
                var station=road.At(Mathf.Lerp(left.travel,right.travel,t));
                ring[i]=new FarmVertex(station.Offset(outward));
                var rear=station.Offset(outward+site.Side*depth);
                if(adjust)
                {
                    // The side lines can lean independently. Keep the rear edge
                    // ordered even on the inside of a tight bend.
                    rear=Move(rear,station.Direction,Mathf.Lerp(left.lean,right.lean,t));
                    var normal=new Vector2(-station.Direction.y,station.Direction.x)*site.Side;
                    float? back=EdgeOffset(blockers,rear,normal,rearReach);
                    if(back.HasValue)rear=Move(rear,normal,back.Value+.03f);
                    if(i>0&&(rear.X-previous.X)*axis.x+(rear.Z-previous.Z)*axis.y<=0)return null;
                    previous=rear;
                }
                ring[^(i+1)]=new FarmVertex(rear);
            }
            return ring;

            (float travel,float lean) Side(float travel,int sign)
            {
                if(!adjust)return (travel,0);
                var station=road.At(travel);
                var along=station.Direction*sign;
                var near=EdgeOffset(blockers,station.Offset(outward+site.Side*.35f),along,sideReach);
                if(!near.HasValue)return (travel,0);
                var middle=EdgeOffset(blockers,station.Offset(outward+site.Side*depth*.65f),along,sideReach);
                float offset=near.Value+.03f;
                float shifted=Mathf.Clamp(travel+sign*offset,0,road.Length);
                float lean=0;
                if(middle.HasValue)
                {
                    // Continue an adjoining side line through the back yard even
                    // when the neighbor stops a few meters short of our rear edge.
                    var atBack=road.At(shifted).Offset(outward+site.Side*depth);
                    var original=station.Offset(outward+site.Side*depth);
                    double moved=(atBack.X-original.X)*along.x+(atBack.Z-original.Z)*along.y;
                    float target=Mathf.Clamp(offset+(middle.Value-near.Value)/.65f,-sideReach,sideReach);
                    lean=sign*Mathf.Clamp(target-(float)moved,-sideReach,sideReach);
                }
                return (shifted,lean);
            }
        }

        // Measure continuous usable frontage after clipping, in road travel meters.
        static float FrontageLength(LotSite site,float target,Paths64 piece)
        {
            float limit=target*.5f+Math.Min(MaxAdjustment,Math.Max(6,target*.30f));
            float offset=site.Side*(FrontOffset(site.Road)+.32f);
            return Extent(-1)+Extent(1);

            float Extent(int sign)
            {
                float low=0,high=Math.Min(limit,sign<0?site.Travel:site.Road.Length-site.Travel);
                while(high-low>.01f)
                {
                    float mid=(low+high)*.5f;
                    var point=site.Road.At(site.Travel+sign*mid).Offset(offset);
                    if(FarmPlotGeometry.Contains(piece,point))low=mid;else high=mid;
                }
                return low;
            }
        }


        bool FitParcel(LotSite site,JurisdictionMap.Area limits,string template,float frontage,float depth,float footprint,
            int stories,float minFit,float minFront,Func<MapPoint,bool> wet,List<TownHome> pending,out TownHome home,ParcelSurvey survey,
            float? requestedSetback=null)=>
            FitParcel(site,limits,template,frontage,depth,footprint,stories,minFit,minFront,wet,pending,out home,survey,
                out _,requestedSetback);

        bool FitParcel(LotSite site,JurisdictionMap.Area limits,string template,float frontage,float depth,float footprint,
            int stories,float minFit,float minFront,Func<MapPoint,bool> wet,List<TownHome> pending,out TownHome home,ParcelSurvey survey,
            out string reason,float? requestedSetback=null,float? fixedWidth=null)
        {
            home=default;
            var road=site.Road;
            float start=site.Travel-frontage*.5f,end=site.Travel+frontage*.5f;
            bool dynamic=map.ManualRoadsOnly||survey?.ExactRow==true;
            reason="Too close to street end";
            if(dynamic)
            {
                if(site.Travel<frontage*.4f||road.Length-site.Travel<frontage*.4f)return false;
                start=Math.Max(0,start);end=Math.Min(end,road.Length);
            }
            else if(start<5||end>road.Length-5)return false;
            // Corner parcels may meet a cross street. Keep the driveway clear
            // of the junction and let the road corridors cut the actual corner.
            float junctionClearance=dynamic?Math.Max(6,frontage*.40f):frontage*.5f+6;
            reason="Driveway too close to junction";
            if(survey!=null)
            {
                foreach(float junction in survey.Junctions)if(Mathf.Abs(junction-site.Travel)<junctionClearance)return false;
            }
            else foreach(var junction in road.Junctions)
                if(junction.Roads.TryGetValue(road,out float junctionTravel)&&
                    Mathf.Abs(junctionTravel-site.Travel)<junctionClearance)return false;
            var at=road.At(site.Travel);
            float outward=site.Side*FrontOffset(road);
            var look=new Vector2(at.Direction.y*site.Side,-at.Direction.x*site.Side);
            float buildingWidth=fixedWidth??Mathf.Min(frontage-RanchCatalog.SideClearance,Mathf.Sqrt(footprint*1.10f));
            float buildingDepth=footprint/buildingWidth;
            float Setback(float houseDepth)=>requestedSetback.HasValue?
                Mathf.Clamp(requestedSetback.Value,0,Math.Max(0,depth-houseDepth-.5f)):RanchCatalog.Setback(depth);
            var place=at.Offset(outward+site.Side*(Setback(buildingDepth)+buildingDepth*.5f));
            if(!ValidPoint(place)){reason="Building center outside map";return false;}
            bool detached=Array.IndexOf(ParcelSizes,template)>=0;
            // The procedural fallback and the selected house need not have
            // the same footprint. A smaller house may fit a clipped corner.
            bool fallbackFits=(limits==null||limits.Contains(place))&&(survey!=null||Dry(place,wet));
            var building=BuildingCorners(place,at.Direction,buildingWidth,buildingDepth);
            float ground=survey==null?map.GroundHeight(place):0;
            if(survey==null&&fallbackFits)foreach(var p in building)
                if(!Dry(p.Point,wet)||Mathf.Abs(map.GroundHeight(p.Point)-ground)>3){fallbackFits=false;break;}
            if(!detached&&!fallbackFits){reason="Building outside city or unsuitable terrain";return false;}

            var bounds=new FarmBounds(site.Edge.X,site.Edge.Z,site.Edge.X,site.Edge.Z)
                .Expanded(frontage*.5+depth+(dynamic?2*MaxAdjustment:0)+3);
            var blockers=new Paths64();
            if(survey!=null)
            {
                survey.Collect(bounds,blockers);
                if(pending!=null)
                    foreach(var item in pending)blockers.AddRange(FarmPlotGeometry.Paths(item.parcel.boundary));
            }
            else
            {
                CollectSiteBlockers(bounds,blockers);
                if(pending!=null)
                    foreach(var item in pending)blockers.AddRange(FarmPlotGeometry.Paths(item.parcel.boundary));
                map.Farms.CollectTownBlockers(bounds,blockers);
                foreach(var street in map.Roads.PathsNear(bounds.Center,Math.Max(bounds.Width,bounds.Height)*.5+35))
                    blockers.AddRange(FarmPlotGeometry.Road(street));
                if(road.Road.id==0)blockers.AddRange(FarmPlotGeometry.Road(road));
            }

            var ring=LotOutline(site,start,end,frontage,depth,blockers,dynamic&&survey?.ExactRow!=true);
            if(ring==null){reason="Lot edges cross or pinch frontage";return false;}
            var shape=new Paths64{FarmPlotGeometry.Path(ring)};
            // Use only actual intersections for clipping. The wider survey above
            // exists to find edges just beyond the nominal parcel.
            var actual=Clipper.GetBounds(shape);
            blockers.RemoveAll(path=>{
                var box=Clipper.GetBounds(path);
                return box.right<actual.left||box.left>actual.right||box.bottom<actual.top||box.top>actual.bottom;
            });
            // Check the coordinates that will actually be stored. Both the outline
            // and intersections with a slanted municipal boundary round to cm.
            bool clipped=limits!=null&&!InsideCity(shape[0]);
            if(clipped)
            {
                var perimeter=new Path64(limits.Perimeter.Count-1);
                for(int i=0;i<limits.Perimeter.Count-1;i++)
                {
                    var p=limits.Perimeter[i];
                    perimeter.Add(new Point64(Math.Round(p.X*FarmPlotGeometry.Units),Math.Round(p.Z*FarmPlotGeometry.Units)));
                }
                // Leave room for rounding the perimeter, intersection and subsequent cuts.
                var interior=Clipper.InflatePaths(new Paths64{perimeter},-3,JoinType.Miter,EndType.Polygon);
                shape=Clipper.Intersect(shape,interior,FillRule.NonZero);
            }
            if(shape.Count==0){reason="Parcel clipped away by city limits";return false;}
            var pieces=FarmPlotGeometry.Parts(blockers.Count==0?ClipType.Union:ClipType.Difference,shape,
                blockers.Count==0?null:blockers);
            if(blockers.Count>0&&pieces.Exists(OverlapsBlocker))
            {
                // Clipper rounds crossings to centimeters. Retry ambiguous boundaries with a two-centimeter clearance.
                var clearance=Clipper.InflatePaths(Clipper.Union(blockers,FillRule.NonZero),2,JoinType.Miter,EndType.Polygon);
                pieces=FarmPlotGeometry.Parts(ClipType.Difference,shape,clearance);
            }
            MapPoint door=at.Offset(outward+site.Side*.32f);
            bool HasFrontageWidth(Paths64 piece)
            {
                int probes=map.ManualRoadsOnly?Math.Max(2,(int)Math.Ceiling(frontage*minFront/6)):1;
                for(int i=0;i<=probes;i++)
                {
                    float offset=frontage*minFront*(i/(float)probes-.5f);
                    var probe=road.At(site.Travel+offset).Offset(outward+site.Side*.32f);
                    if(!FarmPlotGeometry.Contains(piece,probe))return false;
                }
                return true;
            }
            double minArea=frontage*depth*minFit*FarmPlotGeometry.Units*FarmPlotGeometry.Units;
            reason=pieces.Count==0?"Parcel fully blocked":null;
            foreach(var region in pieces)
            {
                if(Math.Abs(Clipper.Area(region))<minArea)continue;
                if(!FarmPlotGeometry.Contains(region,door)){reason??="Usable area separated from driveway";continue;}
                var piece=region;
                if(survey==null&&!DryParcel(piece,ground,wet))
                {
                    reason="Too little buildable area after checking water and grade";
                    if(!dynamic)continue;
                    // Restrict expensive shoreline tracing to otherwise usable lots
                    // that fail live terrain validation. Workers never sample water.
                    var land=new FarmPlotGeometry.WorkableGround(p=>Dry(p,wet)&&!NaturalWater(p)&&Mathf.Abs(map.GroundHeight(p)-ground)<=20);
                    piece=null;
                    foreach(var part in land.Clip(region))
                        if(FarmPlotGeometry.Contains(part,door)){piece=part;break;}
                    if(piece==null||Math.Abs(Clipper.Area(piece))<minArea||!DryParcel(piece,ground,wet))continue;
                }
                if(piece.Count>12||piece.Exists(path=>path.Count>260)){reason="Parcel outline too complex";continue;}
                if(OverlapsBlocker(piece)){reason="Clipped parcel still overlaps an obstacle";continue;}
                if(!HasFrontageWidth(piece)){reason="Frontage interrupted";continue;}
                if(clipped&&!InsideCity(piece[0])){reason="Parcel crosses city limits";continue;}
                float width=dynamic?FrontageLength(site,frontage,piece):frontage;
                if(width<frontage*minFront-.03f){reason="Too little continuous frontage";continue;}
                // Give an irregular plot one alternate design if the first
                // has a blocked driveway, steep corner or clipped roofline.
                int ranchId=0,excluded=0;
                double lotAcres=FarmPlotGeometry.Acres(piece);
                for(int attempt=0;detached&&attempt<2;attempt++)
                {
                    int id=RanchCatalog.Select(site.Edge.X,site.Edge.Z,width,depth,excluded,lotAcres);
                    if(id==0)break;
                    var ranch=RanchCatalog.Get(id);
                    var center=at.Offset(outward+site.Side*(Setback(ranch.Depth)+ranch.Depth*.5f));
                    if(!FitsRanch(piece,center,ranch)){excluded=id;continue;}
                    ranchId=id;
                    place=center;
                    buildingWidth=ranch.Width;
                    buildingDepth=ranch.Depth;
                    stories=ranch.Stories;
                    break;
                }
                // Workers fit geometry only. ValidatePrepared checks the full
                // foundation and approach against live water on the main thread.
                if(ranchId==0)
                {
                    if(!fallbackFits){reason="No house fits inside limits on suitable terrain";continue;}
                    var plan=new Paths64{FarmPlotGeometry.Path(building)};
                    if(Math.Abs(Clipper.Area(Clipper.Difference(plan,piece,FillRule.NonZero)))>.5)
                    {reason="House footprint crosses parcel boundary";continue;}
                    if(survey==null&&map.IsProcedural&&
                        !DryHome(place,at,road.Profile.HalfWidth,buildingWidth,buildingDepth,wet,out reason))return false;
                }
                if(survey==null&&DriveCrossesReservation(place,DriveEdge(site,at),3.4f))
                {reason="Driveway crosses a reserved street";return false;}
                if(survey==null&&PadReserved(place,at,buildingWidth,buildingDepth))
                {reason="Building pad overlaps a reserved street";return false;}
                home=new TownHome{x=place.X,z=place.Z,heading=Mathf.Atan2(look.x,look.y)*Mathf.Rad2Deg,
                    parcel=new TownParcel{roadId=road.Road.id,boundary=FarmPlotGeometry.Rings(piece),template=template,
                        accessX=at.Point.X,accessZ=at.Point.Z,frontage=width,stories=stories,
                        buildingWidth=buildingWidth,buildingDepth=buildingDepth,ranchId=ranchId}};
                reason=null;
                return true;
            }
            reason??="Too little contiguous parcel area";
            return false;

            bool InsideCity(Path64 path)
            {
                MapPoint Vertex(Point64 point)=>new(point.X/FarmPlotGeometry.Units,point.Y/FarmPlotGeometry.Units);
                for(int i=0,j=path.Count-1;i<path.Count;j=i++)
                    if(!limits.ContainsSegment(Vertex(path[j]),Vertex(path[i])))return false;
                return true;
            }

            bool FitsRanch(Paths64 piece,MapPoint center,RanchSpec ranch)
            {
                if(!ContainsHouse(piece,center,at.Direction,ranch)||
                    !GarageAccess(site,center,ranch,piece,wet,survey==null))return false;
                if(survey!=null)return true;
                if(!Dry(center,wet))return false;
                float grade=map.GroundHeight(center);
                foreach(var p in BuildingCorners(center,at.Direction,ranch.Width,ranch.Depth))
                    if(!Dry(p.Point,wet)||Mathf.Abs(map.GroundHeight(p.Point)-grade)>3)return false;
                return DryParcel(piece,grade,wet)&&
                    (!map.IsProcedural||DryHome(center,at,road.Profile.HalfWidth,ranch.Width,ranch.Depth,wet));
            }

            bool OverlapsBlocker(Paths64 piece)
            {
                if(blockers.Count==0)return false;
                if(Intersects(piece,blockers))return true;
                // Rounding a crossing to centimeters can leave a short wedge
                // against one angled edge that disappears in the combined
                // clipping pass. Retry that fit with the normal clearance.
                if(blockers.Count==1)return Intersects(blockers,piece);
                if(blockers.Exists(r=>!Clipper.IsPositive(r)))return false;
                var box=FarmPlotGeometry.Bounds(piece);
                foreach(var ring in blockers)
                {
                    var single=new Paths64{ring};
                    if(box.Overlaps(FarmPlotGeometry.Bounds(single))&&
                        (Intersects(piece,single)||Intersects(single,piece)))return true;
                }
                return false;
            }
        }

        // Check the entire reservation, not just its four corners. A notch
        // can cross a wall even when all of the vertices lie on the property.
        internal static bool ContainsHouse(Paths64 piece,MapPoint center,Vector2 axis,RanchSpec ranch)
        {
            var envelope=BuildingCorners(center,axis,ranch.Width+RanchCatalog.SideClearance,ranch.Depth);
            var required=new Paths64{FarmPlotGeometry.Path(envelope)};
            return Math.Abs(Clipper.Area(Clipper.Difference(required,piece,FillRule.NonZero)))<=.5;
        }

        bool DryParcel(Paths64 piece,float ground,Func<MapPoint,bool> wet)
        {
            var bounds=FarmPlotGeometry.Bounds(piece);
            if(CutsChannel(piece,bounds))return false;
            foreach(var ring in piece)
                foreach(var vertex in ring)
                {
                    var point=new MapPoint(vertex.X/FarmPlotGeometry.Units,vertex.Y/FarmPlotGeometry.Units);
                    if(!Dry(point,wet)||NaturalWater(point)||map.ManualRoadsOnly&&Mathf.Abs(map.GroundHeight(point)-ground)>20)return false;
                }
            for(double z=bounds.Bottom+4;z<bounds.Top;z+=14)
            for(double x=bounds.Left+4;x<bounds.Right;x+=14)
            {
                var p=new MapPoint(x,z);
                if(FarmPlotGeometry.Contains(piece,p)&&(!Dry(p,wet)||NaturalWater(p)||Mathf.Abs(map.GroundHeight(p)-ground)>20))return false;
            }
            return true;
        }

        static FarmVertex[] BuildingCorners(MapPoint center,Vector2 axis,float width,float depth)
        {
            var normal=new Vector2(-axis.y,axis.x);
            var left=Move(center,axis,-width*.5f);
            var right=Move(center,axis,width*.5f);
            return new[]{new FarmVertex(Move(left,normal,-depth*.5f)),new FarmVertex(Move(right,normal,-depth*.5f)),
                new FarmVertex(Move(right,normal,depth*.5f)),new FarmVertex(Move(left,normal,depth*.5f))};
        }

        // Claims are stored at centimeter precision, so touching edges are allowed and any shared interior is rejected.
        internal bool OverlapsProperty(Paths64 shape,bool includeReservations=false)
        {
            var bounds=FarmPlotGeometry.Bounds(shape);
            var blockers=new Paths64();
            CollectPropertyBlockers(bounds,blockers);
            if(includeReservations){CollectReservations(bounds,blockers);CollectSurveys(bounds,blockers);}
            return blockers.Count>0&&Math.Abs(Clipper.Area(Clipper.Intersect(shape,blockers,FillRule.NonZero)))>.5;
        }

        bool ParcelBoundaryClear(Paths64 shape,Acquisition acquisition=null)=>CheckParcelBoundary(shape,out _,acquisition);

        bool CheckParcelBoundary(Paths64 shape,out string reason,Acquisition acquisition=null,TownParcel own=null)
        {
            var bounds=FarmPlotGeometry.Bounds(shape);
            var blockers=new Paths64();
            CollectSiteBlockers(bounds,blockers,own);
            acquisition?.Project(bounds,blockers);
            map.Farms.CollectTownBlockers(bounds,blockers);
            if(Intersects(shape,blockers)){reason="Parcel overlaps property or a reserved street";return false;}
            if(OverlapWithClaim(shape,bounds,projected:acquisition==null?null:blockers))
            {reason="Parcel overlaps an adjacent title";return false;}
            foreach(var road in map.Roads.PathsNear(bounds.Center,Math.Max(bounds.Width,bounds.Height)*.5+35))
                if(bounds.Overlaps(road.LabCorridorBounds)&&Intersects(shape,FarmPlotGeometry.Road(road))){reason="Parcel overlaps pavement";return false;}
            reason=null;
            return true;
        }

        // Use both operand orders at centimeter precision. A cut that adds
        // a vertex on a sloped boundary can round into either adjoining lot.
        bool OverlapWithClaim(Paths64 shape,FarmBounds bounds,Claim ignore=null,Paths64 projected=null)
        {
            foreach(var claim in ClaimsIn(bounds))
            {
                if(claim==ignore||projected!=null&&!projected.Contains(claim.Shape[0]))continue;
                if(Intersects(shape,claim.Shape)||Intersects(claim.Shape,shape))return true;
            }
            return false;
        }

        internal void CollectPropertyBlockers(FarmBounds area,Paths64 result)
        {
            foreach(var claim in ClaimsIn(area))result.AddRange(claim.Shape);
        }

        internal IEnumerable<Claim> ClaimsIn(FarmBounds area)=>ClaimsIn(parcelIndex,area);

        static IEnumerable<Claim> ClaimsIn(Dictionary<long,List<Claim>> index,FarmBounds area)
        {
            if(index.Count==0)yield break;
            HashSet<Claim> seen=null;
            foreach(long key in ClaimKeys(area))
                if(index.TryGetValue(key,out var entries))
                    foreach(var claim in entries)
                        if(claim.Bounds.Overlaps(area)&&(seen??=new()).Add(claim))yield return claim;
        }

        void IndexHome(Town town,TownHome home,bool notify=true)
        {
            var claim=new Claim(home);
            town.Claims.Add(claim);
            if(notify&&map.ManualRoadsOnly)town.Frontage.Invalidate(claim.Bounds.Samples,newClaim:true);
            IndexClaim(claim,notify);
        }

        void IndexClaim(Claim claim,bool notify)
        {
            claim.LabIndexed=true;
            IndexClaim(parcelIndex,claim);
            if(notify&&claim.Boundary is {Length:>0})ParcelSurfaceChanged?.Invoke(claim.Bounds);
        }

        static void IndexClaim(Dictionary<long,List<Claim>> index,Claim claim)
        {
            foreach(long key in ClaimKeys(claim.Bounds))
            {
                if(!index.TryGetValue(key,out var entries))index[key]=entries=new();
                entries.Add(claim);
            }
        }

        void RemoveClaims(Town town)
        {
            foreach(var claim in town.Claims)
            {
                if(claim.Boundary is {Length:>0})ParcelSurfaceChanged?.Invoke(claim.Bounds);
                UnindexClaim(claim);
            }
        }

        void UnindexClaim(Claim claim)
        {
            claim.LabIndexed=false;
            foreach(long key in ClaimKeys(claim.Bounds))
            {
                var entries=parcelIndex[key];
                entries.Remove(claim);
                if(entries.Count==0)parcelIndex.Remove(key);
            }
        }

        static long ClaimKey(int x,int z)=>((long)x<<32)|(uint)z;
        static IEnumerable<long> ClaimKeys(FarmBounds bounds)
        {
            for(int z=(int)(bounds.Bottom/ClaimBucket);z<=(int)(bounds.Top/ClaimBucket);z++)
            for(int x=(int)(bounds.Left/ClaimBucket);x<=(int)(bounds.Right/ClaimBucket);x++)yield return ClaimKey(x,z);
        }

        static bool ValidParcel(TownParcel parcel,double extent=TerrainMap.Extent,bool tower=false)
        {
            if(parcel!=null&&(parcel.subdivisionId<0||parcel.lotId<0||(parcel.subdivisionId==0)!=(parcel.lotId==0)))return false;
            if(parcel?.boundary==null||parcel.boundary.Length==0)return parcel==null||
                parcel.ranchId==0&&parcel.roadId==0&&string.IsNullOrEmpty(parcel.template);
            if((parcel.template==TowerTemplate)!=tower||(tower?parcel.stories!=TowerFloors:parcel.stories is <1 or >4))return false;
            if(parcel.template==null||parcel.template.Length>32||parcel.roadId<=0||
                !ValidPoint(parcel.Access,extent)||!(parcel.frontage>=5&&parcel.frontage<=(parcel.template=="rural_home"?650:400))||
                !(parcel.buildingWidth>=1&&parcel.buildingWidth<=200)||!(parcel.buildingDepth>=1&&parcel.buildingDepth<=200)||
                parcel.boundary.Length>12)return false;
            if(parcel.ranchId!=0)
            {
                var ranch=RanchCatalog.Get(parcel.ranchId);
                if(ranch==null||parcel.stories!=ranch.Stories||Array.IndexOf(ParcelSizes,parcel.template)<0||
                    Mathf.Abs(parcel.buildingWidth-ranch.Width)>.001f||
                    Mathf.Abs(parcel.buildingDepth-ranch.Depth)>.001f)return false;
            }
            foreach(var ring in parcel.boundary)
            {
                if(ring?.points==null||ring.points.Length<3||ring.points.Length>(parcel.template=="rural_home"?4096:260))return false;
                foreach(var p in ring.points)if(!ValidPoint(p.Point,extent))return false;
            }
            return true;
        }
    }
}
