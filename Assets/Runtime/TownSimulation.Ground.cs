using System;
using System.Collections.Generic;
using Clipper2Lib;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownSimulation
    {
        // The simulated water surface can be lower than the sampled bed, or
        // hidden by a road. Keep the original channel in the land survey.
        // Only materialize the protected stretches near actual city projects.
        const string ChannelConflict="River channel or bank";
        const string WaterConflict="Water at street edge";
        const string CrossSlopeConflict="Steep cross slope";
        const double BankClearance=2;
        HeadwaterNetwork channels;
        readonly Dictionary<int,Paths64> channelBanks=new();

        void RiverBanks(FarmBounds area,Paths64 result)
        {
            var streams=map.World?.Shores?.Streams;
            if(streams==null)return;
            if(streams!=channels){channels=streams;channelBanks.Clear();}
            const int n=WorldAtlas.Size;
            int Cell(double x)=>Math.Clamp((int)(x/streams.CellSize),0,n-1);
            int left=Cell(area.Left),bottom=Cell(area.Bottom),right=Cell(area.Right),top=Cell(area.Top);
            HashSet<int> seen=left==right&&bottom==top?null:new();
            for(int z=bottom;z<=top;z++)
            for(int x=left;x<=right;x++)
            {
                int cell=z*n+x;
                for(int j=streams.Offsets[cell];j<streams.Offsets[cell+1];j++)
                {
                    int index=streams.Indices[j];
                    if(seen!=null&&!seen.Add(index))continue;
                    var s=streams[index];
                    double reach=Math.Max(s.R0,s.R1)+BankClearance+1;
                    if(Math.Max(s.X0,s.X1)+reach<area.Left||Math.Min(s.X0,s.X1)-reach>area.Right||
                        Math.Max(s.Z0,s.Z1)+reach<area.Bottom||Math.Min(s.Z0,s.Z1)-reach>area.Top)continue;
                    if(!channelBanks.TryGetValue(index,out var banks))
                    {
                        var line=new Path64{new Point64(s.X0*Land.Units,s.Z0*Land.Units),
                            new Point64(s.X1*Land.Units,s.Z1*Land.Units)};
                        // A small dry verge also covers the rounding at bends.
                        banks=Clipper.InflatePaths(new Paths64{line},(reach-1)*Land.Units,
                            JoinType.Round,EndType.Round,2,Land.Units*.10);
                        channelBanks.Add(index,banks);
                    }
                    result.AddRange(banks);
                }
            }
        }

        bool CutsChannel(Paths64 polygon,FarmBounds box)
        {
            if(map.World?.Shores?.Streams==null)return false;
            var banks=new Paths64();
            RiverBanks(box,banks);
            return Intersects(polygon,banks);
        }

        bool NaturalWater(MapPoint p)=>map.World?.Shores is {} shores?shores.Signed(p.X,p.Z)>=0:
            map.IsProcedural&&map.WaterKind(p.X,p.Z)!=0;

        bool StreetGround(RoadNetwork.Path path,Func<MapPoint,bool> wet,out string problem)
        {
            problem=null;
            if(path.Structured)return true;
            var footprint=Land.Road(path);
            if(CutsChannel(footprint,Land.Bounds(footprint)))
            {problem=ChannelConflict;return false;}
            float half=FrontOffset(path);
            foreach(var station in path.Stations)
            {
                var a=station.Offset(-half);
                var b=station.Offset(half);
                if(NaturalWater(station.Point)||NaturalWater(a)||NaturalWater(b)||
                    wet!=null&&(wet(station.Point)||wet(a)||wet(b)))
                {problem=WaterConflict;return false;}
                if(Math.Abs(map.GroundHeight(a)-map.GroundHeight(b))>half*.55f)
                {problem=CrossSlopeConflict;return false;}
            }
            return true;
        }

        // Conceptual street lines also stop at a river. A bridge supplied by
        // the regional network or player remains usable for routing.
        bool CrossesBank(MapPoint a,MapPoint b,float width)
        {
            if(!map.IsProcedural)return false;
            var strip=new Paths64{StripOutline(a,b,width,false)};
            if(CutsChannel(strip,Land.Bounds(strip)))return true;
            int count=Math.Max(1,(int)Math.Ceiling(Math.Sqrt(DistanceSquared(a,b))/8));
            for(int j=0;j<=count;j++)
            {
                double t=(double)j/count;
                if(NaturalWater(new MapPoint(a.X+(b.X-a.X)*t,a.Z+(b.Z-a.Z)*t)))return true;
            }
            return false;
        }
    }
}
