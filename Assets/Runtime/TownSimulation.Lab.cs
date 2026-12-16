using System;
using System.Collections.Generic;
using Clipper2Lib;
using UnityEngine;
using static ProjectCounty.Foundation.FarmPlotGeometry;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownSimulation
    {
        // The lab owns a detached result and its own survey enumerator. Even a
        // cancellation midway through a row cannot publish a town reservation.
        internal IEnumerable<byte> PreviewBlock(Block source,Block result,BlockLabSettings settings,
            BlockLabDiagnostics diagnostics,Func<MapPoint,bool> wet)
        {
            if(source==result||Blocks.Contains(result))throw new ArgumentException("A preview needs a detached result.");
            var face=source.Face;
            result.Face=face;
            result.Ready=false;
            result.Lots.Clear();
            var trial=new LabTrial(settings,diagnostics,face.Key);
            var best=new BlockLayout(face,trial);
            if(BlockDisplay.OutlineOnly(face))diagnostics.message="Select a block under 5 km on each axis.";
            else if(best.Spans.Count==0)diagnostics.message="No eligible frontage. Enable a local road.";
            else
            {
                var open=VacantLand(face);
                double available=Acres(open);
                if(available<.2)diagnostics.message="Less than 0.2 vacant acres.";
                else
                {
                    foreach(byte step in CoordinatedRows(best,open,wet))yield return step;
                    foreach(byte step in Redistribute(best,wet))yield return step;
                    if(best.Spans.Count>1&&best.Area<available*.995)
                    {
                        var alternate=new BlockLayout(face,trial);
                        alternate.Spans.Reverse();
                        foreach(byte step in CoordinatedRows(alternate,open,wet))yield return step;
                        foreach(byte step in Redistribute(alternate,wet))yield return step;
                        if(alternate.Area>best.Area+.0001)best=alternate;
                    }
                    if(best.Lots.Count==0)diagnostics.message="No lots fit. Try smaller lots or more frontage.";
                }
            }
            result.Lots.AddRange(best.Lots);
            result.Ready=true;
        }

        enum Proposal { Accepted,Unavailable,TooSmall,FailedFit,FailedGroup }

        // Per-run controls are deliberately passed to the trial, never stored
        // on the simulation. Independent salts keep size, rear and building
        // choices stable when another control changes at the same location.
        sealed class LabTrial
        {
            internal readonly BlockLabSettings Settings;
            readonly BlockLabDiagnostics diagnostics;
            readonly uint seed;

            internal LabTrial(BlockLabSettings settings,BlockLabDiagnostics diagnostics,uint key)
            {
                Settings=settings;
                this.diagnostics=diagnostics;
                seed=unchecked(key^(uint)settings.seed*0x9e3779b9u);
            }

            internal void Record(Proposal outcome)
            {
                diagnostics.attempts++;
                switch(outcome)
                {
                    case Proposal.Unavailable:diagnostics.failedSite++;break;
                    case Proposal.TooSmall:diagnostics.failedSize++;break;
                    case Proposal.FailedFit:diagnostics.failedFit++;break;
                    case Proposal.FailedGroup:diagnostics.failedAccess++;break;
                }
            }

            // The municipal range remains a soft envelope in automatic mode.
            // Outside city limits the manual target supplies the missing band.
            internal Vector2 Range(JurisdictionMap.Area city,MapPoint point)
            {
                if(Settings.autoAcres&&city!=null)return AcreRange(city.SettlementPhase(point));
                float spread=Math.Max(.15f,Settings.variation);
                return new Vector2(Math.Max(.2f,Settings.acres*(1-spread)),Settings.acres*(1+spread));
            }

            internal float Area(JurisdictionMap.Area city,MapPoint point,Vector2 range)
            {
                float nominal=Settings.autoAcres&&city!=null?(range.x+range.y)*.5f:Settings.acres*SquareMetresPerAcre;
                float scale=1+Settings.variation*(2*Roll(seed^SiteSeed(point))-1);
                return Mathf.Clamp(nominal*scale,range.x,range.y);
            }

            internal bool TryRear(MapPoint point)=>Roll(seed^SiteSeed(point)^0xb53fa123u)<Settings.rearChance;

            internal float Setback(MapPoint point)
            {
                float scale=1+Settings.setbackVariation*(2*Roll(seed^SiteSeed(point)^0x846ca68bu)-1);
                return Settings.setback*.3048f*scale;
            }
        }

        // The garage test checks the apron. A road-centred approach must
        // also stay inside the property, including on a clipped corner.
        bool ClearLabApproach(LotSite site,TownHome home,Paths64 shape,Func<MapPoint,bool> wet)
        {
            var road=site.Road;
            var entry=road.At(site.Travel);
            if(!LandAccess.ClearDriveway(map,home.Point,entry.Point,road.Profile.HalfWidth,wet))return false;
            double length=Math.Sqrt(DistanceSquared(home.Point,entry.Point));
            for(double d=FrontOffset(road)+.51;d<length;d+=2)
            {
                var point=new MapPoint(entry.Point.X+(home.x-entry.Point.X)*d/length,
                    entry.Point.Z+(home.z-entry.Point.Z)*d/length);
                if(!Contains(shape,point))return false;
            }
            return true;
        }
    }
}
