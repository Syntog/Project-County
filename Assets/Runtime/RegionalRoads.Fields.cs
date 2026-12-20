using System;
using System.Collections.Generic;
using Path=ProjectCounty.Foundation.RoadNetwork.Path;

namespace ProjectCounty.Foundation
{
    public sealed partial class RegionalRoads
    {
        void FieldRoads()
        {
            // Pick different stations along the trade routes. Rank the whole
            // region so the first roads surveyed cannot take every farm road.
            var sites=new List<(Path road,RoadNetwork.Station entry,uint seed,float priority)>();
            foreach(var road in rural)
            {
                token.ThrowIfCancellationRequested();
                if(!roads.Roads.ContainsKey(road.Road.id)||road.Structured||road.Length<1500)continue;
                uint seed=unchecked((uint)world.Recipe.seed^(uint)road.Road.Start.X*73856093u^
                    (uint)road.Road.Start.Z*19349663u^(uint)road.Road.End.X*83492791u);
                var entry=road.At(road.Length*(.16f+.68f*FarmPlotGeometry.Roll(seed)));
                var p=entry.Point;
                float soil=world.Fertility(p.X,p.Z);
                if(soil<25||world.Counties.CityAt(p)!=null||
                    road.Junctions.Exists(j=>Math.Abs(j.Roads[road]-entry.Distance)<280))continue;
                float priority=soil-22*world.Woodland(p.X,p.Z)+65*FarmPlotGeometry.Roll(seed^0x2c1b3c6du);
                sites.Add((road,entry,seed,priority));
            }
            sites.Sort((a,b)=>a.priority!=b.priority?b.priority.CompareTo(a.priority):
                a.road.Road.id.CompareTo(b.road.Road.id));
            var built=new List<MapPoint>();
            foreach(var site in sites)
            {
                token.ThrowIfCancellationRequested();
                var p=site.entry.Point;
                if(built.Exists(q=>(p.X-q.X)*(p.X-q.X)+(p.Z-q.Z)*(p.Z-q.Z)<2600*2600))continue;
                if(!FarmDistrict(site.road,site.entry,site.seed))continue;
                built.Add(p);
                if(built.Count>=centers.Count)break;
            }
            // An island beyond bridge range may have only one community.
            // Still give its outlying holdings a gravel route into town.
            foreach(var c in centers)
            {
                if(c.Links!=0)continue;
                token.ThrowIfCancellationRequested();
                var street=roads.Roads[c.Main];
                uint seed=(uint)(world.Recipe.seed+c.Index);
                for(int i=0;i<4;i++)
                {
                    if(i==2&&c.Across!=0)street=roads.Roads[c.Across];
                    var end=street.At(i%2==0?0:street.Length);
                    if(!FarmDistrict(street,end,seed+(uint)i))continue;
                    built.Add(end.Point);
                    break;
                }
            }
            if(built.Count!=0)return;
            // Sparse mountain maps may have no long route through fertile land.
            foreach(var c in centers)
            {
                var street=roads.Roads[c.Main];
                if(FarmDistrict(street,street.At(street.Length*.27f),(uint)(world.Recipe.seed+c.Index)))break;
            }
        }

        bool FarmDistrict(Path approach,RoadNetwork.Station entry,uint seed)
        {
            const double right=Math.PI*.5;
            float Roll()=>FarmPlotGeometry.Roll(seed=unchecked(seed+0x9e3779b9u));
            int Side()=>Roll()<.5f?1:-1;
            bool surveyed=Roll()<(world.Recipe.type=="PL"?.87f:.19f);
            double Length()=>surveyed?402.336*(1+(int)(Roll()*4)):300+Roll()*1250;
            double Skew()=>surveyed?0:(Roll()-.5)*.91;
            static MapPoint Along(MapPoint p,double a,double length)=>
                new(p.X+Math.Cos(a)*length,p.Z+Math.Sin(a)*length);

            // A flat survey can cross an older diagonal. Elsewhere favor the
            // gentler and more fertile side of the road for the first branch.
            double direction=Math.Atan2(entry.Direction.y,entry.Direction.x)+right;
            direction=surveyed?Math.Round(direction/right)*right:direction+Skew();
            double reach=Length();
            double Score(double angle)
            {
                var p=Along(entry.Point,angle,reach);
                if(p.X<0||p.X>draft.ExtentMetres||p.Z<0||p.Z>draft.ExtentMetres)return double.MinValue;
                return world.Fertility(p.X,p.Z)-Math.Abs(draft.GroundHeight(p)-entry.Height);
            }
            if(Score(direction+Math.PI)>Score(direction))direction+=Math.PI;

            var branches=new List<Path>(6);
            if(!Add(approach,entry.Point,direction,reach))
            {
                direction+=Math.PI;
                if(!Add(approach,entry.Point,direction,reach))return false;
            }
            if(Roll()<(surveyed?.60f:.24f))Add(approach,entry.Point,direction+Math.PI,Length());

            // A road may end at a single holding, bend around a field or
            // branch several times. Narrow access drives are always leaves.
            int extras=(int)(Roll()*(surveyed?5:4));
            for(int i=0;i<extras;i++)Spur(false);
            int drives=branches.Count>=3&&Roll()<.48f?2:1;
            for(int i=0;i<drives;i++)
                for(int attempt=0;attempt<3;attempt++)if(Spur(true))break;
            return true;

            bool Spur(bool lane)
            {
                var parent=branches[(int)(Roll()*branches.Count)];
                bool extend=Roll()<.34f;
                var at=parent.At(parent.Length*(extend?1:.26f+.55f*Roll()));
                if(parent.Junctions.Exists(j=>Math.Abs(j.Roads[parent]-at.Distance)<80))return false;
                double angle=Math.Atan2(at.Direction.y,at.Direction.x);
                if(!extend||surveyed||Roll()<.35f)angle+=Side()*right;
                return Add(parent,at.Point,angle+Skew(),lane?85+Roll()*430:Length(),lane);
            }

            bool Add(Path parent,MapPoint from,double angle,double length,bool lane=false)
            {
                var type=lane?RoadType.NarrowLane:RoadType.RuralGravel;
                for(int attempt=0;attempt<3;attempt++,length*=.57)
                {
                    var tip=Along(from,angle,length);
                    if(length<65||!Surface(from,tip,type,parent.Road.id,0,out int id))continue;
                    var path=roads.Roads[id];
                    // Don't fold a branch back across the through route or
                    // create a private shortcut between two public roads.
                    if(path.Junctions.Count==1&&path.Junctions[0].Roads.ContainsKey(parent)&&ClearEnd(path,parent))
                    {
                        if(!lane)branches.Add(path);
                        return true;
                    }
                    roads.Remove(id);
                }
                return false;
            }

            // Leave a visible field between a dead end and another road. Also
            // check earlier dead ends which a later branch might nearly touch.
            bool ClearEnd(Path path,Path parent)
            {
                const double gap=80;
                var tip=path.Road.End;
                foreach(var other in roads.PathsNear(tip,gap))
                    if(other!=path&&other!=parent&&Separation(tip,other.Nearest(tip).Point)<gap)return false;
                foreach(var branch in branches)
                {
                    if(branch==parent||branch.Junctions.Exists(j=>j.Roads[branch]>branch.Length-1))continue;
                    var end=branch.Road.End;
                    if(Separation(end,path.Nearest(end).Point)<gap)return false;
                }
                return true;
            }
        }
    }
}
