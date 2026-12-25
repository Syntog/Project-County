using System;
using System.Collections.Generic;
using Clipper2Lib;
using UnityEngine;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;
using Street=ProjectCounty.Foundation.RoadNetwork.Path;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownSimulation
    {
        // Each probe represents an equal area of residential land. Roads,
        // occupied sites, working farms and water cannot skew the sample.
        readonly struct LotBand
        {
            internal readonly float Min,Max,Phase;
            internal readonly int Samples;
            internal readonly bool Mixed;
            internal LotBand(float low,float high,float phase,int count,int core,int fringe)
            {
                Samples=count;
                Min=low/count;Max=high/count;Phase=phase/count;
                Mixed=count>=12&&Math.Min(core,fringe)*6>=count;
            }
        }

        LotBand SurveyBand(Town town,Paths64 shape,List<Street> roads,Func<MapPoint,bool> wet)
        {
            var box=Land.Bounds(shape);
            int nx=Math.Clamp((int)Math.Ceiling(box.Width/45),4,16);
            int nz=Math.Clamp((int)Math.Ceiling(box.Height/45),4,16);
            var excluded=new Paths64();
            CollectSiteBlockers(box,excluded);
            map.Farms.CollectTownBlockers(box,excluded);
            foreach(var road in roads)
            {
                if(road.Road.structure==RoadStructure.Tunnel)continue;
                var strip=Land.Road(road);
                if(box.Overlaps(Land.Bounds(strip)))excluded.AddRange(strip);
            }
            var plots=new List<(FarmBounds box,Path64 path)>();
            foreach(var ring in excluded)plots.Add((Land.Bounds(new Paths64{ring}),ring));
            float min=0,max=0,sum=0;
            int count=0,core=0,fringe=0;
            var distant=new List<MapPoint>();
            var focus=Land.Interior(shape);
            var local=new List<Street>();
            foreach(var road in roads)
                if(HasFrontage(road)&&box.Expanded(145).Contains(road.Nearest(focus).Point))local.Add(road);
            for(int j=0;j<nz;j++)
            for(int i=0;i<nx;i++)
            {
                var p=new MapPoint(box.Left+(i+.5)*box.Width/nx,box.Bottom+(j+.5)*box.Height/nz);
                if(!Land.Contains(shape,p)||Blocked(p)||NaturalWater(p)||!Dry(p,wet))continue;
                bool reachable=false;
                foreach(var road in local)
                    if(DistanceSquared(road.Nearest(p).Point,p)<=145*145){reachable=true;break;}
                if(reachable)Add(p);else distant.Add(p);
            }
            // A search area can extend hundreds of acres beyond the first
            // row of development. Remote land informs the next neighborhood
            // once it has an approach, rather than setting the core's size.
            if(count<4)foreach(var p in distant)Add(p);
            if(count==0)Add(Land.Interior(shape));
            return new LotBand(min,max,sum,count,core,fringe);

            void Add(MapPoint p)
            {
                float phase=Mathf.Clamp01(town.Limits.SettlementPhase(p));
                var range=AcreRange(phase);
                min+=range.x;max+=range.y;sum+=phase;count++;
                if(phase<=.39f)core++;
                if(phase>=.58f)fringe++;
            }
            bool Blocked(MapPoint p)
            {
                var point=new Point64(p.X*Land.Units,p.Z*Land.Units);
                foreach(var entry in plots)
                    if(entry.box.Contains(p)&&Clipper.PointInPolygon(point,entry.path)!=PointInPolygonResult.IsOutside)return true;
                return false;
            }
        }

        // Economic pressure pulls the choice toward the smaller end of the
        // weighted band. Nearby developed blocks provide the other anchor.
        // Only unsurveyed land follows a sustained change in phase.
        void SelectLotStandard(Town t,CityDevelopment city,NeighborhoodPlan d,LotBand band)
        {
            float intensity=Mathf.Clamp01((d.jobs+Math.Max(0,d.forecast-d.available))/
                (float)Math.Max(8,d.acres*.55));
            uint seed=t.LayoutSeed^((uint)d.id*2654435761u);
            float fraction=.5f-.35f*intensity+.10f*(Land.Roll(seed)-.5f);
            float target=Mathf.Lerp(band.Min,band.Max,fraction);
            var sizes=new List<float>();
            var neighbors=Land.Bounds(d.Shape).Expanded(95);
            foreach(var claim in t.Claims)
            {
                if(!neighbors.Contains(claim.Home.Point))continue;
                double acres=Land.Acres(claim.Shape);
                if(acres>=.05&&acres<=14)sizes.Add((float)acres);
            }
            if(sizes.Count>0)
            {
                sizes.Sort();
                target=Mathf.Lerp(target,Mathf.Clamp(sizes[sizes.Count/2],band.Min,band.Max),
                    Mathf.Min(.78f,sizes.Count*.09f));
            }
            target=Mathf.Clamp(Mathf.Round(target*100)/100,band.Min,band.Max);
            d.phaseSamples=band.Samples;
            if(d.lotAcres>0)
            {
                if(Math.Abs(target-d.lotAcres)<=d.lotAcres*.12f&&d.lotAcres>=band.Min&&d.lotAcres<=band.Max)
                {
                    d.minimumLot=band.Min;d.maximumLot=band.Max;
                    d.pendingSince=0;d.pendingLot=0;return;
                }
                if(d.pendingSince==0||Math.Sign(d.pendingLot-d.lotAcres)!=Math.Sign(target-d.lotAcres))
                    d.pendingSince=city.review;
                d.pendingLot=target;
                if(city.review-d.pendingSince<12)return;
            }
            // Publish the band and target together. A short-lived change
            // should not make an established standard appear out of range.
            d.minimumLot=band.Min;d.maximumLot=band.Max;
            d.lotAcres=target;d.standardReview=city.review;
            d.pendingSince=0;d.pendingLot=0;
            // Long rows use moderately deep lots. Keep some near-square
            // blocks and allow the site to vary either way by one step.
            d.depthRatio=Land.Roll(seed^0xa85c36b1u)<.40f?1.25f:1.5f;
            d.designed=0;
        }

        static float BlockRatio(NeighborhoodPlan d,MapPoint origin,uint seed)
        {
            float choice=Land.Roll(seed^SiteSeed(origin));
            return Mathf.Clamp(d.depthRatio+(choice<.28f?-.25f:choice>.72f?.25f:0),1,1.75f);
        }
    }
}
