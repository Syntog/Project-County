using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownSimulation
    {
        static readonly float[][] StreetTurns={
            new[]{90f,-90f,0f,28f,-28f,55f,-55f},
            new[]{70f,-70f,0f,35f,-35f,90f,-90f},
            new[]{0f,30f,-30f,66f,-66f,90f,-90f}
        };
        static readonly float[][] StreetLengths={
            new[]{84f,60f,40f},new[]{66f,52f,38f},new[]{96f,68f,45f}
        };
        static readonly float[] Spacing={47,42,52};

        sealed class StreetPlan
        {
            internal RoadRequest? Request;
            internal List<TownHome> Sites;
            internal string Reason;
        }

        // Compare the next buildable frontage to a new block once the core starts filling.
        // Revisit periodically as households move in, and immediately when all frontage is full.
        static bool NeedsStreetReview(Town town,int streetCount, LotSite? frontage)
        {
            if(!frontage.HasValue)return true;
            if(BranchBeforeLots(town,streetCount))return true;
            if(town.LastDecision.action=="Opened street"||town.homes.Count%5!=0)return false;
            float block=Spacing[town.Layout];
            return town.homes.Count>=10&&frontage.Value.Score>=block*block;
        }

        // Once both sides of a short street fill in there may be no room for a
        // crossing. Consider one perpendicular connection before selling the lots.
        // Requiring three buildings per segment prevents a chain of empty roads.
        // With additional player streets, use the established blocks first.
        static bool BranchBeforeLots(Town town,int streetCount)=>streetCount<=town.roads.Count&&
            town.LastDecision.action=="Opened street"&&
            town.roads.Count%2==0&&town.homes.Count>=town.roads.Count*3;

        IEnumerable<byte> PlanStreet(GrowthReview work,List<RoadNetwork.Path> streets,LotSite? frontage,
            Func<MapPoint,bool> wet,StreetPlan plan)
        {
            var town=work.Town;
            double bestStreet=double.PositiveInfinity;
            int reviewed=0;
            const int candidateBudget=24;
            bool branch=BranchBeforeLots(town,streets.Count);
            bool preferJunction=frontage.HasValue||town.roads.Count>1&&(town.Layout!=2||town.roads.Count%3==0);
            if(branch&&map.Roads.Roads.TryGetValue(town.LastDecision.roadId,out var fresh))
            {
                var at=fresh.At(fresh.Length>=62?fresh.Length*.52f:fresh.Length);
                Vector2 across=new(-at.Direction.y,at.Direction.x);
                foreach(byte step in Extend(at,across,0,true))yield return step;
                foreach(byte step in Extend(at,-across,0,true))yield return step;
                if(plan.Request.HasValue||frontage.HasValue)yield break;
            }
            if(frontage is LotSite next)
            {
                // This point already passed the parcel fit test on this side of the street.
                // It can provide access even when both ends of a through road lie outside town.
                foreach(byte step in TryBranch(next.Road,next.Travel,next.Side))yield return step;
            }
            // A single blocked junction can consume the whole preview budget.
            // When frontage is exhausted start with a new street, then rotate
            // through alternatives even on reviews that upgraded a building.
            int first=0;
            if(streets.Count>0&&!frontage.HasValue)
                first=town.LastDecision.action is "Waited" or "Added density"?
                    town.LastDecision.review%streets.Count:streets.Count-1;
            for(int i=0;i<streets.Count&&reviewed<candidateBudget;i++)
            {
                var path=streets[(first+i)%streets.Count];
                var start=path.Stations[0];var end=path.Stations[^1];
                if(preferJunction)
                    foreach(byte step in TrySideStreet(path))yield return step;
                foreach(byte step in TryEnd(end,end.Direction,path.Road.id))yield return step;
                foreach(byte step in TryEnd(start,-start.Direction,0))yield return step;
                if(!preferJunction)
                    foreach(byte step in TrySideStreet(path))yield return step;
            }

            IEnumerable<byte> TrySideStreet(RoadNetwork.Path path)
            {
                if(path.Length<70)yield break;
                float middle=path.Nearest(town.Center).Distance;
                float gap=Spacing[town.Layout];
                int side=((town.LayoutSeed+(uint)town.roads.Count)&1)==0?-1:1;
                for(int i=0;i<5&&reviewed<candidateBudget;i++)
                {
                    int offset=(i+1)/2*(i%2==0?-1:1);
                    foreach(byte step in TryBranch(path,middle+offset*gap,side))yield return step;
                }
            }

            IEnumerable<byte> TryBranch(RoadNetwork.Path path,float distance,int side)
            {
                if(distance<25||distance>path.Length-25)yield break;
                var at=path.At(distance);
                float gap=Spacing[town.Layout];
                if(!town.Limits.Contains(at.Point)||path.Junctions.Exists(node=>DistanceSquared(at.Point,node.Point)<gap*gap))
                    yield break;
                Vector2 across=new(-at.Direction.y*side,at.Direction.x*side);
                foreach(byte step in Extend(at,across,0,true))yield return step;
                foreach(byte step in Extend(at,-across,0,true))yield return step;
            }

            IEnumerable<byte> TryEnd(RoadNetwork.Station end,Vector2 outward,int continuation)
            {
                if(!town.Limits.Contains(end.Point))yield break;
                foreach(byte step in Extend(end,outward,continuation,false))yield return step;
            }

            IEnumerable<byte> Extend(RoadNetwork.Station end,Vector2 outward,int continuation,bool sideStreet)
            {
                if(reviewed>=candidateBudget)yield break;
                float[] turns=StreetTurns[town.Layout],lengths=StreetLengths[town.Layout];
                bool firstExtension=town.roads.Count==1;
                int turnCount=sideStreet?2:turns.Length;
                float handedness=((town.LayoutSeed+(uint)town.roads.Count)&1)==0?1:-1;
                int minimumSites=TownGrowthRules.Current.tuning.version_one.minimum_street_sites;
                foreach(float length in lengths)
                for(int i=0;i<turnCount;i++)
                {
                    if(reviewed>=candidateBudget)yield break;
                    float turn=sideStreet?(i==0?0:26*handedness):i==0&&firstExtension?0:turns[i]*handedness;
                    if(firstExtension&&!sideStreet&&i>0&&turn==0)turn=turns[0]*handedness;
                    MapPoint destination=Move(end.Point,Rotate(outward,turn),length);
                    if(!town.Limits.ContainsSegment(end.Point,destination))continue;
                    bool curved=Mathf.Abs(turn) is >=24 and <=55;
                    MapPoint? control=curved?Move(end.Point,outward,length*.55f):null;
                    var request=RoadRequest.Between(end.Point,destination,control,continuation,RoadType.LocalStreet);
                    reviewed++;
                    bool valid=TryStreet(request,town.Limits,wet,out var proposal);
                    yield return 0;
                    if(!valid||
                        proposal.Road.startRoadId==0||proposal.Road.endRoadId==proposal.Road.startRoadId||
                        !map.Roads.HasStreetRoom(proposal,Spacing[town.Layout]))continue;
                    var sites=new List<TownHome>(minimumSites+1);
                    foreach(byte step in PreviewStreetLots(work,proposal,wet,minimumSites+1,sites))yield return step;
                    if(sites.Count<minimumSites)continue;
                    bool link=proposal.Road.endRoadId!=0;
                    double score=proposal.Length/sites.Count+(sideStreet==preferJunction?0:7)+
                        (curved?(town.Layout==1?-8:4):0)-(link?13:0)+Mathf.Abs(turn)*.07+
                        Math.Sqrt(DistanceSquared(end.Point,town.Center))*.025;
                    if(frontage.HasValue&&!branch)
                    {
                        double nearest=double.PositiveInfinity;
                        foreach(var lot in sites)
                            nearest=Math.Min(nearest,Math.Sqrt(DistanceSquared(lot.parcel.Access,town.Center)));
                        // Price the pavement per usable lot and credit the new block for its usable frontage.
                        score+=nearest-Spacing[town.Layout]*sites.Count/minimumSites;
                        if(score>=Math.Sqrt(frontage.Value.Score))continue;
                    }
                    if(score>=bestStreet)continue;
                    bestStreet=score;plan.Request=request;plan.Sites=sites;
                    plan.Reason=link?"Linked existing streets and opened frontage":
                        curved?"A curved branch opened usable lots":sideStreet?"A side street opened usable lots":
                        "Extended a street to open usable lots";
                }
            }
        }
    }
}
