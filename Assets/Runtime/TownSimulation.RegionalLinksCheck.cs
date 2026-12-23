#if UNITY_EDITOR || COUNTY_CAPTURE_SMOKE
using System;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownSimulation
    {
        public static void VerifyRegionalLinks()
        {
            const double x=20000,z=20000;
            var center=new MapPoint(x,z);
            Verify(false);
            Verify(true);

            void Verify(bool split)
            {
                var borders=split?new[]{Border(-1000,0),Border(0,1000)}:new[]{Border(-1000,1000)};
                var counties=split?new[]{County(1,-500),County(2,500)}:new[]{County(1,0)};
                var catalog=new JurisdictionMap(new JurisdictionMap.Definition{
                    mapId="regional-link-check",borders=borders,areas=counties});
                var map=new TerrainMap(catalog,manualRoadsOnly:true);
                map.BeginStroke();
                map.Dab(center,1000,1,7,BrushMode.Flatten,160);
                map.EndStroke();
                var sim=map.Towns;
                var roads=map.Roads;
                var west=new RoadRecord{id=1,x0=x-440,z0=z,x1=x-260,z1=z,y0=160,y1=160,type=RoadType.LocalStreet};
                var east=new RoadRecord{id=2,x0=x+260,z0=z,x1=x+440,z1=z,y0=160,y1=160,type=RoadType.Collector};
                roads.Replace(new[]{west,east});
                sim.Receive(City(1,-350));
                sim.Receive(City(2,350));
                bool Review(Func<MapPoint,bool> wet=null)
                {
                    var work=new GrowthReview{Town=sim.towns[2]};
                    foreach(var step in sim.ReviewRegionalLink(work,wet)){}
                    return work.Grew;
                }

                Check(!Review(),"Regional construction ignored the road setting.");
                roads.RegionalAccess=true;
                Check(!Review(p=>Math.Abs(p.X-x)<25),"A regional road crossed a flooded strip.");
                west.turnaround=true;
                roads.Replace(new[]{west,east});
                Check(!Review(),"A regional road used a cul-de-sac.");
                west.turnaround=false;
                roads.Replace(new[]{west,east});
                var blocked=City(2,350);
                blocked.homes[0]=new TownHome{x=x+175,z=z};
                sim.Receive(blocked);
                Check(!Review()&&roads.Roads.Count==2,"A regional road took private land or left an unfinished approach.");
                sim.Receive(City(2,350));
                var before=sim.Export();
                int sent=0;
                roads.Built+=(p,cuts)=>sent++;
                Check(Review()&&sent==1&&roads.Roads.Count==3,"The joint survey failed to build one public link.");
                var result=sim.towns[2].LastDecision;
                var link=roads.Roads[result.roadId];
                Check(link.Road.type==(split?RoadType.RegionalHighway:RoadType.PavedCounty)&&
                    link.Junctions.Count==2&&RoadNetwork.ConnectedTo(roads.Roads[1]).Contains(2)&&
                    result.action=="Regional link","Incorrect jurisdiction or disconnected route.");
                var guest=new TerrainMap(catalog,manualRoadsOnly:true);
                guest.Roads.Replace(roads.Export());
                guest.Towns.Replace(before);
                guest.Towns.ReceiveGrowth(result,default,false);
                Check(guest.Towns.towns[2].roads.Count==1&&guest.Towns.towns[2].LastDecision.roadId==link.Road.id&&
                    RoadNetwork.ConnectedTo(guest.Roads.Roads[1]).Contains(2),"A peer lost or misattributed the regional road.");
                result.review+=RegionalInterval-1;
                sim.towns[2].LastDecision=result;
                Check(!Review()&&roads.Roads.Count==3,"A second survey duplicated an existing public connection.");
            }

            JurisdictionMap.Vertex Point(double dx,double dz)=>new(){x=x+dx,z=z+dz};
            JurisdictionMap.Border Border(double left,double right)=>new(){points=new[]{Point(left,-1000),
                Point(right,-1000),Point(right,1000),Point(left,1000),Point(left,-1000)}};
            JurisdictionMap.AreaDefinition County(int id,double offset)=>new(){id="county-"+id,name="County "+id,
                label=Point(offset,0),ring=new[]{id}};
            TownRecord City(int id,double offset)
            {
                var homes=new TownHome[18];
                for(int i=0;i<homes.Length;i++)homes[i]=new TownHome{x=x+offset+(i%9-4)*17,z=z+(i<9?-22:22)};
                return new TownRecord{id=id,x=x+offset,z=z,roads=new[]{id},homes=homes,
                    decision=new TownGrowthDecision{townId=id,review=RegionalInterval-1}};
            }
            static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
        }
    }
}
#endif
