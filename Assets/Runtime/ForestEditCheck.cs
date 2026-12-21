#if UNITY_EDITOR
using System;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public static class ForestEditCheck
    {
        public static void Verify()
        {
            var map=new TerrainMap(manualRoadsOnly:true);
            var guest=new TerrainMap();
            using var session=new TerrainSession(map);
            double mid=TerrainMap.Extent*.5;
            MapPoint At(double x,double z)=>new(TerrainMap.ShoreX(mid)+21500+x,mid+8000+z);
            var clearing=At(1600,200);
            var neighbor=At(1660,200);
            var dab=new TerrainSession.Dab{x=clearing.X,z=clearing.Z,radius=35,
                mode=BrushMode.Raise,strength=.8f,seconds=.1f};
            Require(!map.ForestCleared(clearing),"unaltered land was cleared");
            session.Sculpt(dab);
            session.FinishSculpt();
            guest.ReplayDab(clearing,dab.radius,dab.strength,dab.seconds,dab.mode,dab.target);
            Require(Cleared(map)&&Cleared(guest),"a sculpt or guest replay moved the clearing");
            map.Committed+=guest.ApplyRemote;
            Require(map.Undo()&&!map.ForestCleared(clearing)&&!guest.ForestCleared(clearing),
                "undo left a clearing behind");
            Require(map.Redo()&&Cleared(map)&&Cleared(guest),"redo did not restore the clearing");
            map.Committed-=guest.ApplyRemote;

            // A cut and an equal fill both disturb roots, even where their
            // interpolated heights cancel. Ignore very small brush tails.
            const int x=66000,z=65000;
            TerrainMap.SavedSample Change(int i,float delta)=>new(){x=i,z=z,height=map.UneditedSample(i,z)+delta};
            map.ApplyRemote(new[]{Change(x,-1),Change(x+1,1),Change(x+2,.02f)});
            Require(map.ForestCleared(new MapPoint((x+.5)*TerrainMap.Spacing,z*TerrainMap.Spacing))&&
                !map.ForestCleared(new MapPoint((x+2)*TerrainMap.Spacing,z*TerrainMap.Spacing)),
                "cut and fill canceled, or a brush tail cleared an untouched neighbor");

            map.BeginStroke();
            map.Dab(At(0,0),720,1,7,BrushMode.Flatten,100);
            map.EndStroke();
            Require(session.BuildRoad(RoadRequest.Between(At(-355,0),At(355,0),null,type:RoadType.LocalStreet))&&
                session.PlaceIndustry(At(0,30),IndustryKind.Factory),"missing test street or building");
            var yard=At(-180,-40);
            var orchard=Field(1,FarmLand.Orchard,-300,-220);
            map.Farms.Receive(new FarmRecord{id=1,accessRoad=1,x=yard.X,z=yard.Z,
                parcels=new[]{orchard,Field(2,FarmLand.Woodland,-130,-40)}});
            CheckLand(map);
            var state=new GameState{focusX=clearing.X,focusZ=clearing.Z,range=300,pitch=62};
            using var restored=new TerrainSession(guest);
            restored.LoadSave(TerrainMap.ParseSave(map.CreateSave(null,state),guest));
            CheckLand(guest);
            Debug.Log("Forest edits passed. Sculpt, replay, undo, redo, road, pads and planted parcels after reload.");

            bool Cleared(TerrainMap m)=>m.ForestCleared(clearing)&&!m.ForestCleared(neighbor);
            FarmParcel Field(int id,FarmLand land,double left,double right)=>new()
            {
                id=id,land=land,rowAngle=.73f,
                rings=FarmPlotGeometry.Rings(FarmPlotGeometry.Box(
                    new FarmBounds(At(left,0).X,At(0,-145).Z,At(right,0).X,At(0,-16).Z)))
            };
            void CheckLand(TerrainMap m)
            {
                Require(Cleared(m)&&m.Roads.ClearsTrees(At(160,0))&&!m.Roads.ClearsTrees(At(160,30))&&
                    m.Farms.OnFarmPad(yard)&&m.Towns.Workplaces.Count==1&&
                    m.Towns.ClearsTrees(m.Towns.Workplaces[0].site.Point),"lost clearing, road or pad");
                var rows=m.Farms.PlotAt(At(-260,-85));
                Require(rows?.Record.land==FarmLand.Orchard&&FarmFieldMask.RowAngle(rows.Record)==FarmFieldMask.RowAngle(orchard)&&
                    m.Farms.PlotAt(At(-80,-85))?.Wooded==true,"lost orchard alignment or woodland");
            }
        }

        static void Require(bool ok,string message)
        {
            if(!ok)throw new InvalidOperationException("Forest edits: "+message);
        }
    }
}
#endif
