#if UNITY_EDITOR || COUNTY_CAPTURE_SMOKE
using System;
using Clipper2Lib;
using UnityEngine;
using Block=ProjectCounty.Foundation.TownSimulation.Block;
using static ProjectCounty.Foundation.FarmPlotGeometry;

namespace ProjectCounty.Foundation
{
    public static class BlockPlanningCheck
    {
        static readonly string[] Names={"rectangle","curved","large","deep"};

        // All surveys use dry, level ground inside the same municipality.
        // Build the road records directly to keep the corners independent of snapping.
        internal static MapPoint SetUp(TerrainMap map,int fixture)
        {
            var town=map.Jurisdictions.Find("kingsford");
            var center=new MapPoint(town.Label.X+new[]{450,1320,1930,390}[fixture],town.Label.Z);
            MapPoint At(double x,double z)=>new(center.X+x,center.Z+z);
            map.BeginStroke();
            map.Dab(center,fixture>=2?930:560,1,10,BrushMode.Flatten,160);
            map.EndStroke();

            int id=0;
            void Link(MapPoint a,MapPoint b,MapPoint? bend=null)
            {
                Check(town.Contains(a)&&town.Contains(b),"Block fixture crossed the city limit.");
                Check(map.Roads.Add(new RoadRecord{id=++id,type=RoadType.LocalStreet,
                    x0=a.X,z0=a.Z,x1=b.X,z1=b.Z,y0=160,y1=160,
                    curved=bend.HasValue,bendX=bend?.X??0,bendZ=bend?.Z??0}),"Invalid fixture road.");
            }

            if(fixture==1)
            {
                var a=At(-265,-110);var b=At(240,-145);var c=At(285,110);var d=At(-215,146);
                Link(a,b,At(-20,-225));Link(b,c);Link(c,d,At(45,65));Link(d,a);
            }
            else
            {
                var (x,z)=fixture switch {2=>(430,305),3=>(340,260),_=>(200,91)};
                Link(At(-x,-z),At(x,-z));Link(At(x,-z),At(x,z));
                Link(At(x,z),At(-x,z));Link(At(-x,z),At(-x,-z));
            }
            return center;
        }

        public static void Verify()
        {
            for(int fixture=0;fixture<Names.Length;fixture++)
            {
                var map=new TerrainMap(manualRoadsOnly:true);
                var center=SetUp(map,fixture);
                var sim=map.Towns;
                while(!sim.StepNetwork()){}
                Check(sim.Blocks.Count==1,"Expected one enclosed block.");
                var block=sim.Blocks[0];
                while(!sim.StepPlan(block,null)){}
                var parcels=new Paths64();
                foreach(var lot in block.Lots)parcels.AddRange(Paths(lot.home.parcel.boundary));
                double acres=Acres(Clipper.Intersect(block.Face.Land,Clipper.Union(parcels,FillRule.NonZero),FillRule.NonZero));
                Debug.Log($"Block planning {Names[fixture]}: {block.Lots.Count} lots, {acres:F3}/{block.Face.Area:F3} ac, {acres/block.Face.Area:P2} covered.");
                Check(acres/block.Face.Area>=(fixture==0?.99:fixture==1?.94:.95),
                    "Excess unplanned land in "+Names[fixture]);
                Check((block.Face.Area>100)==(fixture==2),"Unexpected acreage in "+Names[fixture]);
                Check(block.Lots.Count>0,"No planned lots in "+Names[fixture]);
                Validate(map,block);

                // Re-enter the incremental survey without changing any ownership.
                // Every proposed polygon, site, and driveway must agree, in order.
                var before=block.Lots.ConvertAll(l=>JsonUtility.ToJson(l.home));
                block.Invalidate("Check repeatability");
                while(!sim.StepPlan(block,null)){}
                Check(block.Lots.Count==before.Count,"Repeated survey changed the lot count.");
                for(int i=0;i<before.Count;i++)
                    Check(before[i]==JsonUtility.ToJson(block.Lots[i].home),"Repeated survey moved a proposed home or fence.");
                if(fixture==0)VerifyOccupation(map,block,center);
                if(fixture==1)
                {
                    // A central wet patch must stay clear even when neighboring
                    // properties would otherwise be enlarged across it.
                    bool Wet(MapPoint p)=>Math.Abs(p.X-center.X)<38&&Math.Abs(p.Z-center.Z)<38;
                    block.Invalidate("Wet ground");
                    while(!sim.StepPlan(block,Wet)){}
                    Check(block.Lots.Count>0,"One wet patch ruled out all dry frontage.");
                    foreach(var item in block.Lots)
                        Check(!Contains(Paths(item.home.parcel.boundary),center),"Reclaimed land crossed water.");
                    Validate(map,block);
                }
                if(fixture==3)
                {
                    Check(block.Lots.Exists(l=>new MapMeasurements(l.home.Point,l.site.Edge).Feet>200),
                        "Deep block lost all rear-access properties.");
                    var homes=block.Lots.ConvertAll(l=>l.home);
                    sim.Receive(new TownRecord{id=1,x=center.X,z=center.Z,roads=new[]{1,2,3,4},homes=homes.ToArray()});
                    var copy=new TerrainMap(manualRoadsOnly:true);
                    SetUp(copy,fixture);
                    copy.Towns.Replace(sim.Export());
                    var restored=copy.Towns.Towns[1].Homes;
                    Check(restored.Count==homes.Count,"Block lost homes on reload.");
                    for(int i=0;i<restored.Count;i++)
                        Check(JsonUtility.ToJson(restored[i].parcel)==JsonUtility.ToJson(homes[i].parcel),
                            "Reload changed a driveway or property boundary.");
                }
            }
            Debug.Log("Block planning passed. Land coverage, access, ownership and repeatable surveys verified.");
        }

        static void Validate(TerrainMap map,Block block)
        {
            var view=new BlockDisplay(block);
            foreach(byte step in view.Build(map,block)){}
            Check(Math.Abs(view.Used+view.Reserved+view.Available+view.Blocked-block.Face.Area)<.001,
                "Utilization overlay does not account for every acre.");
            Check(view.Issues==0&&view.Missing==0,"Displayed plan contains invalid or inaccessible lots.");
            var claimed=new Paths64();
            map.Towns.CollectPropertyBlockers(block.Face.Box,claimed);
            map.Farms.CollectTownBlockers(block.Face.Box,claimed);
            foreach(var item in block.Lots)
            {
                var shape=Paths(item.home.parcel.boundary);
                var lot=new BlockDisplay.Lot(map,item.home,shape,true);
                Check(lot.Access&&!lot.Invalid,"Proposed lot is invalid or has no usable driveway.");
                Check(Acres(Clipper.Difference(shape,block.Face.Land,FillRule.NonZero))<.0001,
                    "Proposed lot escaped the block.");
                Check(Math.Abs(Clipper.Area(Clipper.Intersect(shape,claimed,FillRule.NonZero)))<=.5,
                    "Planned polygon overlaps another property.");
                foreach(var street in map.Roads.Roads.Values)
                    Check(Math.Abs(Clipper.Area(Clipper.Intersect(shape,Road(street),FillRule.NonZero)))<=.5,
                        "Proposed lot encroaches on a road.");
                claimed.AddRange(shape);
            }
        }

        static void VerifyOccupation(TerrainMap map,Block block,MapPoint center)
        {
            var sim=map.Towns;
            Check(block.Lots.Count>=4,"Need a starter town and at least one further reservation.");
            var homes=block.Lots.GetRange(0,3).ConvertAll(item=>item.home);
            var occupied=homes.ConvertAll(h=>JsonUtility.ToJson(h.parcel));
            sim.Receive(new TownRecord{id=1,x=center.X,z=center.Z,roads=new[]{1,2,3,4},homes=homes.ToArray()});
            while(!sim.StepPlan(block,null)){}
            Validate(map,block);
            var reserved=block.Lots.ConvertAll(l=>JsonUtility.ToJson(l.home.parcel));
            sim.Advance(5.1,null);
            var town=sim.Towns[1];
            Check(town.Homes.Count==4&&reserved.Contains(JsonUtility.ToJson(town.Homes[3].parcel)),
                "Town growth bypassed the approved parcel.");
            block.Invalidate("Resurvey around claimed lots");
            while(!sim.StepPlan(block,null)){}
            Validate(map,block);
            for(int i=0;i<occupied.Count;i++)
                Check(occupied[i]==JsonUtility.ToJson(town.Homes[i].parcel),"Replanning changed an occupied property.");
        }

        static void Check(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
    }
}
#endif
