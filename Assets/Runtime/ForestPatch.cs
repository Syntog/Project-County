using System;
using System.Collections.Generic;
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

        public ForestPatch(TerrainMap map,int sx,int sz,Vector3[] sizes)
        {
            X=sx;Z=sz;
            uint key=map.Atlas?.DetailKey??0x817c9f5eu;
            bool islands=map.World?.Recipe.type=="AR";
            bool fields=map.Farms.HasPlots;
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
                if(!planted&&map.ForestCleared(p)||!Clear(map,p))return;
                var scale=ForestHabitat.Scale(model,seed);
                var bounds=Vector3.Scale(scale,sizes[model]);
                var turn=Quaternion.Euler(0,ForestHabitat.Yaw(model,seed),0);
                float width=Math.Max(bounds.x,bounds.z);
                if(width>3)
                {
                    double r=width*.36;
                    if(!Clear(map,new MapPoint(p.X+r,p.Z))||!Clear(map,new MapPoint(p.X-r,p.Z))||
                       !Clear(map,new MapPoint(p.X,p.Z+r))||!Clear(map,new MapPoint(p.X,p.Z-r)))return;
                }
                Plants.Add(new Plant{Model=model,Root=p.RelativeTo(new MapPoint(sx*Unit,sz*Unit)),
                    Scale=scale,Span=Math.Max(width,bounds.y),Turn=turn});
            }
        }

        static uint Seed(int x,int z,uint key)=>unchecked((uint)x*0x9e3779b9u+(uint)z*0x85ebca6bu+key);

        static bool Clear(TerrainMap map,MapPoint p)
        {
            if(map.World?.Shores!=null?map.World.Shores.Signed(p.X,p.Z)>=0:map.WaterKind(p.X,p.Z)!=0)return false;
            return !map.Roads.ClearsTrees(p)&&!map.Towns.ClearsTrees(p)&&
                !map.Towns.OnBuildingPad(p)&&!map.Farms.OnFarmPad(p);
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
