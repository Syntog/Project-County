using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using static ProjectCounty.Foundation.FarmPlotGeometry;

namespace ProjectCounty.Foundation
{
    // A patch is always 16 by 16 survey cells. Only the root's projection
    // onto a displayed triangle changes when a terrain tile is replaced.
    internal sealed class ForestPatch
    {
        public const int Size=16;
        const double Unit=TerrainMap.Spacing;
        internal struct Plant
        {
            public int Model;
            public Vector3 Root,Normal,Scale;
            public Quaternion Turn;
            public float Blend,Span;
        }
        internal struct Stand
        {
            public int Start,End;
            public float Switch;
        }

        public readonly int X,Z;
        public readonly List<Plant> Plants=new();
        public readonly List<Stand> Stands=new();
        public int LastFrame;
        public Mesh Surface;

        // Keep exact positions out of the draw loop. Reconstructing them from
        // float mesh coordinates can move a plant across a parcel or cut edge.
        readonly List<(MapPoint Point,float Width)> sites=new();
        float widest;
        bool hasOrchard;
        [Flags] enum Checks { None=0,Water=1,Roads=2,Homes=4,Yards=8,All=Water|Roads|Homes|Yards }

        ForestPatch(int sx,int sz){X=sx;Z=sz;}
        public ForestPatch(TerrainMap map,int sx,int sz,Vector3[] sizes):this(sx,sz)
        {
            Populate(map,sizes,false);
        }

        // The caller supplies a private sample cache backed by the same
        // immutable world. Scene resources and live land use stay on main.
        public static ForestPatch Grow(TerrainMap emptyMap,int sx,int sz,Vector3[] sizes)
        {
            var patch=new ForestPatch(sx,sz);
            patch.Populate(emptyMap,sizes,true);
            return patch;
        }

        void Populate(TerrainMap map,Vector3[] sizes,bool naturalOnly)
        {
            int sx=X,sz=Z;
            uint key=map.Atlas?.DetailKey??0x817c9f5eu;
            bool islands=map.World?.Recipe.type=="AR";
            bool fields=!naturalOnly&&map.Farms.HasPlots;
            var checks=naturalOnly?Checks.Water:Checks.All;
            Func<int,int,float> sample=map.UneditedSample;
            // Survey shelter and soil at fixed 49 m intervals. Use the original
            // relief so a nearby cut cannot change the species of a survivor.
            for(int j=0;j<Size;j+=4)
            for(int i=0;i<Size;i+=4)
            {
                int ax=sx+i+2,az=sz+j+2;
                float height=map.UneditedSample(ax,az);
                if(height>3500)continue;
                float west=map.UneditedSample(ax-2,az),east=map.UneditedSample(ax+2,az);
                float south=map.UneditedSample(ax,az-2),north=map.UneditedSample(ax,az+2);
                var normal=new Vector3(west-east,(float)(4*Unit),south-north).normalized;
                if(normal.y<.80f)continue;
                float fertility=map.Fertility(new MapPoint(ax*Unit,az*Unit));
                var cover=GroundCover.Sample(map,ax,az,height,normal,fertility,sample);
                for(int z=j;z<j+4;z+=2)
                for(int x=i;x<i+4;x+=2)
                {
                    uint cluster=Seed(sx+x,sz+z,key);
                    var stand=new Stand{Start=Plants.Count,Switch=.83f+.34f*Roll(cluster^0x4235b67du)};
                    for(int b=0;b<4;b++)
                    {
                        int px=x+(b&1),pz=z+(b>>1);
                        uint seed=Seed(sx+px,sz+pz,key);
                        var p=new MapPoint((sx+px+.13+.74*Roll(seed))*Unit,
                            (sz+pz+.13+.74*Roll(seed^0xfc7461bdu))*Unit);
                        var plot=fields?map.Farms.PlotAt(p):null;
                        if(plot!=null&&(!plot.Wooded||InLane(plot.Owner,p)))continue;
                        float woods=map.World?.ForestCover(p.X,p.Z)??map.Woodland(p.X,p.Z);
                        var habitat=ForestHabitat.Sample(key,p.X,p.Z,woods,height,normal,
                            cover,islands,plot!=null);
                        if(Roll(seed^0xde445edbu)<habitat.Density)Add(p,habitat.Tree(seed),seed,plot!=null);
                        if(Roll(seed^0xabc574b5u)<habitat.Understory)
                        {
                            var q=new MapPoint((sx+px+.5+.37*(Roll(seed^0x49f098e3u)-.5))*Unit,
                                (sz+pz+.5+.4*(Roll(seed^0x889d2b45u)-.5))*Unit);
                            if(Math.Abs(q.X-p.X)+Math.Abs(q.Z-p.Z)<2.2)continue;
                            if(!fields||map.Farms.PlotAt(q)==plot&&(plot==null||!InLane(plot.Owner,q)))
                                Add(q,habitat.Shrub(seed),seed^0x4418efu,plot!=null);
                        }
                    }
                    stand.End=Plants.Count;
                    if(stand.End>stand.Start)Stands.Add(stand);
                }
            }
            if(fields)Orchards(map,key,Add);

            void Add(MapPoint p,int model,uint seed,bool planted)
            {
                if((!naturalOnly&&!planted&&map.ForestCleared(p))||!Clear(map,p,checks))return;
                var scale=ForestHabitat.Scale(model,seed);
                var bounds=Vector3.Scale(scale,sizes[model]);
                var turn=Quaternion.Euler(0,ForestHabitat.Yaw(model,seed),0);
                float width=Math.Max(bounds.x,bounds.z);
                if(!SpreadClear(map,p,width,checks))return;
                widest=Math.Max(widest,width);
                if(model/4==7)hasOrchard=true;
                sites.Add((p,width));
                Plants.Add(new Plant{Model=model,Root=p.RelativeTo(new MapPoint(sx*Unit,sz*Unit)),
                    Scale=scale,Span=Math.Max(width,bounds.y),Turn=turn});
            }
        }

        static uint Seed(int x,int z,uint key)=>unchecked((uint)x*0x9e3779b9u+(uint)z*0x85ebca6bu+key);

        static bool Clear(TerrainMap map,MapPoint p,Checks checks)
        {
            if((checks&Checks.Water)!=0&&
                (map.World?.Shores!=null?map.World.Shores.Signed(p.X,p.Z)>=0:map.WaterKind(p.X,p.Z)!=0))return false;
            return ((checks&Checks.Roads)==0||!map.Roads.ClearsTrees(p))&&
                ((checks&Checks.Homes)==0||!map.Towns.ClearsTrees(p)&&!map.Towns.OnBuildingPad(p))&&
                ((checks&Checks.Yards)==0||!map.Farms.OnFarmPad(p));
        }

        static bool SpreadClear(TerrainMap map,MapPoint p,float width,Checks checks)
        {
            if(width<=3)return true;
            double r=width*.36;
            return Clear(map,new MapPoint(p.X+r,p.Z),checks)&&Clear(map,new MapPoint(p.X-r,p.Z),checks)&&
                   Clear(map,new MapPoint(p.X,p.Z+r),checks)&&Clear(map,new MapPoint(p.X,p.Z-r),checks);
        }

        bool HasPlots(TerrainMap map)=>map.Farms.HasPlots&&
            map.Farms.PlotsIn(X*Unit,Z*Unit,(X+Size)*Unit,(Z+Size)*Unit).Any();

        public void ApplyLandUse(TerrainMap liveMap,Vector3[] sizes)
        {
            // Planted woods change the habitat rolls. Orchards can add trees
            // even where the natural survey found no viable roots.
            if(HasPlots(liveMap))
            {
                Plants.Clear();Stands.Clear();sites.Clear();
                widest=0;hasOrchard=false;
                Populate(liveMap,sizes,false);
                return;
            }
            Filter(liveMap,false);
        }

        // Keep unaffected trees visible while a changed patch is regrown.
        internal void CullOccupied(TerrainMap map)=>Filter(map,hasOrchard||HasPlots(map));

        void Filter(TerrainMap map,bool fields)
        {
            if(Plants.Count==0)return;
            // Include all four spread probes, even those in adjacent patches.
            var bounds=new FarmBounds(X*Unit,Z*Unit,(X+Size)*Unit,(Z+Size)*Unit).Expanded(Math.Ceiling(widest*.36));
            double reach=bounds.Width*.5;
            var checks=Checks.None;
            if(map.Roads.Roads.Count!=0&&map.Roads.PathsNear(bounds.Center,reach).Any())checks|=Checks.Roads;
            if(map.Towns.ClaimsIn(bounds).Any())checks|=Checks.Homes;
            // NearFarmhouse uses an open circle. Enclose the whole square yard.
            if(map.Farms.NearFarmhouse(bounds.Center,(reach+FarmSimulation.YardHalf)*Math.Sqrt(2)+1))checks|=Checks.Yards;
            bool edits=map.EditCount!=0;
            if(checks==Checks.None&&!edits&&!fields)return;

            int plants=0,stands=0;
            for(int j=0;j<Stands.Count;j++)
            {
                var stand=Stands[j];
                int start=plants;
                for(int i=stand.Start;i<stand.End;i++)
                {
                    var (p,width)=sites[i];
                    var plot=fields?map.Farms.PlotAt(p):null;
                    if(fields)
                    {
                        bool orchard=Plants[i].Model/4==7;
                        if(orchard!=(plot?.Record.land==FarmLand.Orchard))continue;
                        if(plot!=null&&(!orchard&&!plot.Wooded||InLane(plot.Owner,p)))continue;
                    }
                    if(edits&&plot==null&&map.ForestCleared(p))continue;
                    if(checks!=Checks.None&&(!Clear(map,p,checks)||!SpreadClear(map,p,width,checks)))continue;
                    if(plants!=i){Plants[plants]=Plants[i];sites[plants]=sites[i];}
                    plants++;
                }
                if(plants==start)continue;
                stand.Start=start;stand.End=plants;
                Stands[stands++]=stand;
            }
            Plants.RemoveRange(plants,Plants.Count-plants);
            sites.RemoveRange(plants,sites.Count-plants);
            Stands.RemoveRange(stands,Stands.Count-stands);
        }

        static bool InLane(FarmSimulation.Farm farm,MapPoint p)
        {
            double x=p.X-farm.Home.X,z=p.Z-farm.Home.Z;
            var axis=farm.FieldAxis;
            double along=z*axis.x-x*axis.y;
            return along>=0&&along<=43&&Math.Abs(x*axis.x+z*axis.y)<4.5;
        }

        void Orchards(TerrainMap map,uint key,Action<MapPoint,int,uint,bool> add)
        {
            const double spacing=12;
            double left=X*Unit,bottom=Z*Unit,span=Size*Unit;
            foreach(var plot in map.Farms.PlotsIn(left,bottom,left+span,bottom+span))
            {
                if(plot.Record.land!=FarmLand.Orchard)continue;
                var interior=Clipper2Lib.Clipper.InflatePaths(plot.Paths,-3*Units,
                    Clipper2Lib.JoinType.Miter,Clipper2Lib.EndType.Polygon);
                if(interior.Count==0)continue;
                var bounds=new FarmBounds(Math.Max(plot.Bounds.Left,left),Math.Max(plot.Bounds.Bottom,bottom),
                    Math.Min(plot.Bounds.Right,left+span),Math.Min(plot.Bounds.Top,bottom+span));
                double a=FarmFieldMask.RowAngle(plot.Record)*(2*Math.PI/255)-Math.PI;
                double u=Math.Cos(a),v=Math.Sin(a);
                var middle=bounds.Center;
                double col=(middle.X*u+middle.Z*v)/spacing,row=(middle.Z*u-middle.X*v)/spacing;
                double dx=(bounds.Width*Math.Abs(u)+bounds.Height*Math.Abs(v))/(2*spacing);
                double dz=(bounds.Height*Math.Abs(u)+bounds.Width*Math.Abs(v))/(2*spacing);
                int start=Plants.Count;
                for(int j=(int)Math.Ceiling(row-dz);j<=row+dz;j++)
                for(int i=(int)Math.Ceiling(col-dx);i<=col+dx;i++)
                {
                    var p=new MapPoint((i*u-j*v)*spacing,(j*u+i*v)*spacing);
                    if(!bounds.Contains(p)||p.X>=left+span||p.Z>=bottom+span||!Contains(interior,p)||InLane(plot.Owner,p))continue;
                    add(p,28+ForestHabitat.Form(key,i,j),Seed(i,j,key),true);
                }
                if(Plants.Count>start)Stands.Add(new Stand{Start=start,End=Plants.Count,Switch=1});
            }
        }

        // Match the land triangles (including the four-way split in PCW15+)
        // and the shader's displacement toward the coarser level during zoom.
        public void Project(int sx,int sz,int step,bool split,List<Vector3> vertices,List<Vector2> blend)
        {
            const int n=TerrainMap.TileResolution,k=n+1;
            bool morph=blend.Count!=0;
            for(int i=0;i<Plants.Count;i++)
            {
                var plant=Plants[i];
                float x=((X-sx)+plant.Root.x/(float)Unit)/step,z=((Z-sz)+plant.Root.z/(float)Unit)/step;
                int ix=Math.Min(n-1,(int)x),iz=Math.Min(n-1,(int)z);
                float u=x-ix,v=z-iz;
                int a=iz*k+ix,b=a+k,c=a+1,d=b+1;
                if(split)
                {
                    int m=k*k+4*n+iz*n+ix;
                    if(u<v)
                    {
                        if(u+v>1){a=b;b=d;}
                    }
                    else if(u+v>1){a=d;b=c;}
                    else{b=a;a=c;}
                    c=m;
                }
                else if(u+v>1){a=d;(c,b)=(b,c);}
                Vector3 ab=vertices[b]-vertices[a],ac=vertices[c]-vertices[a];
                float wx=x*(float)(step*Unit)-vertices[a].x,wz=z*(float)(step*Unit)-vertices[a].z;
                float det=ab.x*ac.z-ab.z*ac.x;
                float s=(wx*ac.z-wz*ac.x)/det,t=(wz*ab.x-wx*ab.z)/det;
                plant.Normal=Vector3.Cross(ab,ac).normalized;
                plant.Root.y=vertices[a].y+s*ab.y+t*ac.y;
                plant.Blend=morph?blend[a].x*(1-s-t)+blend[b].x*s+blend[c].x*t:0;
                Plants[i]=plant;
            }
        }
    }
}
