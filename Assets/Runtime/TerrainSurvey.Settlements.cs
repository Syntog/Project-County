using System;
using System.Collections.Generic;
using Area=ProjectCounty.Foundation.JurisdictionMap.AreaDefinition;
using Border=ProjectCounty.Foundation.JurisdictionMap.Border;
using Point=ProjectCounty.Foundation.MapPoint;

namespace ProjectCounty.Foundation
{
    // PCW6. Survey potential municipal sites on the completed land before
    // there is any camera, player, road, farm or simulation clock.
    internal sealed partial class TerrainSurvey
    {
        const double Mile=1609.344;
        static readonly string[] Classes={"Hamlet","Village","Town","Small city","Regional city"};
        static readonly double[] Scale={.15,.28,.48,.73,1};
        static readonly double[] NearMiles={1,4,10,30,75},FarMiles={5,12,25,75,150};

        readonly struct Site
        {
            internal readonly int Index,County;
            internal readonly double Score;
            internal readonly string Reason;
            internal Point Center=>new(Index%N+.5,Index/N+.5);
            internal Site(int index,int county,double score,string reason)
            {
                Index=index;County=county;Score=score;Reason=reason;
            }
        }

        Point CountyLabel(List<int> sites)
        {
            double x=0,z=0;
            foreach(int i in sites){x+=i%N;z+=i/N;}
            x/=sites.Count;z/=sites.Count;
            int best=-1;
            double distance=double.PositiveInfinity;
            foreach(int i in sites)
            {
                if(atlas.Water[i]!=0)continue;
                double d=Square(i%N-x)+Square(i/N-z);
                if(d>=distance||atlas.Shores.Signed((i%N+.5)*Cell,(i/N+.5)*Cell)>-.45)continue;
                best=i;distance=d;
            }
            if(best<0)throw new InvalidOperationException("No dry county label in "+recipe.Code);
            return new Point(best%N+.5,best/N+.5);
        }

        // Independent deterministic draws: changing the acceptance of one
        // site never advances a random stream underneath the remaining map.
        uint Draw(int i,int salt)
        {
            unchecked
            {
                uint h=(uint)i*0x9e3779b9u^(uint)recipe.seed*0x85ebca6bu^(uint)salt*0xc2b2ae35u;
                h=(h^(h>>16))*0x7feb352du;
                h=(h^(h>>15))*0x846ca68bu;
                return h^(h>>16);
            }
        }
        double Roll(int i,int salt)=>Draw(i,salt)*(1.0/4294967296);

        // A channel only earns a crossing if a dry opposite bank can be
        // reached through a short run of river cells at a comparable height.
        bool RiverCrossing(int i,int step)
        {
            int j=i+step;
            if(atlas.Water[j]==0)j+=step;
            if(atlas.Water[j]!=3)return false;
            for(int n=0;n<3;n++)
            {
                j+=step;
                if(atlas.Water[j]==0)return Math.Abs(atlas.Surface[j]-atlas.Surface[i])<24;
                if(atlas.Water[j]!=3)return false;
            }
            return false;
        }

        Site Evaluate(GeneratedWorld world,int i,int county)
        {
            if(accessible!=null&&!accessible[i])return default;
            var survey=world.Survey;
            var land=survey.CellAt(i%N,i/N);
            if(!land.Buildable||land.Grade>11||survey.Room(i)<.32f||land.Drainage<.4f)return default;
            var h=atlas.Surface;
            double ridgeX=Math.Min(h[i+7],h[i-7])-h[i],ridgeZ=Math.Min(h[i+7*N],h[i-7*N])-h[i];
            double relief=Math.Max(ridgeX,ridgeZ);
            double market=(atlas.Fertility[i-4]+atlas.Fertility[i+4]+atlas.Fertility[i-4*N]+atlas.Fertility[i+4*N])*.25;
            double potential=land.Settlement*.38+land.Transportation*.22+land.Agriculture*.17+
#if COUNTY_UNREAL
                land.Industry*.08+(recipe.LegacyUnrealSurvey?survey.Room(i)*15:survey.Room(i)*15.0)-land.Grade*.8;
#else
                land.Industry*.08+survey.Room(i)*15-land.Grade*.8;
#endif
            string reason;
            if(RiverCrossing(i,1)||RiverCrossing(i,-1)||RiverCrossing(i,N)||RiverCrossing(i,-N))
            {
                reason="River crossing";potential+=13;
            }
            else if(survey.Harbor(i)){reason="Sheltered harbor";potential+=11;}
            else if(relief>80&&Math.Min(ridgeX,ridgeZ)<40){reason="Valley pass";potential+=10;}
            else if(land.FreshWater>.55f){reason="Freshwater bank";potential+=6;}
            else if(market>65){reason="Market center";potential+=(market-55)*.22;}
            else if(atlas.Forest[i]>60&&land.Transportation>56){reason="Timber district";potential+=5;}
            else if(land.Agriculture>=55&&survey.Room(i)>.8f)reason="Fertile plain";
            else reason="Frontier";
            return new Site(i,county,potential,reason);
        }

        // The atlas cannot resolve a narrow stream or a steep lot. Test the
        // actual terrain along a starter street and two strips of frontage.
        static bool Usable(TerrainMap terrain,Point point,bool seat)
        {
            var local=terrain.Suitability.At(point.X,point.Z);
            if(!local.Buildable||local.Grade>9||local.ConnectedAcres<5)return false;
            int length=seat?250:150;
            for(int side=-1;side<=1;side++)
            {
                float last=0;
                for(int x=-length;x<=length;x+=25)
                {
                    var p=new Point(point.X+x,point.Z+side*35);
                    if(terrain.WaterKind(p.X,p.Z)!=0)return false;
                    float h=terrain.GroundHeight(p);
                    if(h<=WaterFlow.SeaLevel+.25f||x>-length&&Math.Abs(h-last)>2.5)return false;
                    last=h;
                }
            }
            return true;
        }

        // A stratified survey keeps both distant islands and the interior in
        // contention. Select a local opportunity before comparing trade areas.
        void Distribute(GeneratedWorld world,ushort[] ownership)
        {
            var terrain=seatTerrain??new TerrainMap(Catalog(),world:world);
            // Test the whole street width, including narrow channels between the
            // frontage samples. Check this even with roads off so toggling them
            // cannot rename, move or invalidate a settlement.
            var streets=seatStreets??(recipe.version>=9?new RegionalRouting(terrain,token):null);
            var commons=recipe.version>=12?RuralReserves(world):null;
            var candidates=new List<Site>();
            var local=new List<Site>[polygons.Count];
            for(int n=0;n<local.Length;n++)local[n]=new List<Site>();
            for(int z=0;z<N;z+=16)
            for(int x=0;x<N;x+=16)
            {
                if(x==0)token.ThrowIfCancellationRequested();
                Site best=default;
                double priority=0;
                for(int dz=0;dz<16;dz+=4)
                for(int dx=0;dx<16;dx+=4)
                {
                    int key=(z+dz)*N+x+dx;
                    uint jitter=Draw(key,1);
                    int u=x+dx+(int)(jitter&3),v=z+dz+(int)((jitter>>2)&3);
                    if(u<8||v<8||u>=N-8||v>=N-8)continue;
                    int i=v*N+u;
                    if(atlas.Water[i]!=0)continue;
                    var site=Evaluate(world,i,ownership[i]);
                    if(site.Reason==null)continue;
                    double weight=site.Score+Roll(i,2)*8;
                    if(weight<=priority)continue;
                    priority=weight;best=site;
                }
                if(best.Reason==null)continue;
                local[best.County].Add(best);
                candidates.Add(best);
            }

            var accepted=new List<(Point center,int rank)>();
            var cityNames=recipe.version>=9?PlaceNames.Shuffle(PlaceNames.Cities,recipe.seed,0x43495459):null;
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // A county's administrative center balances access and centrality.
            // Never award the role to the largest population during growth.
            for(int id=0;id<local.Length;id++)
            {
                token.ThrowIfCancellationRequested();
                var center=areas[id].label.Point;
                double Merit(Site s)=>s.Score-.09*Math.Sqrt(Square(s.Center.X-center.X/Cell)+Square(s.Center.Z-center.Z/Cell));
                int Compare(Site a,Site b)
                {
                    int byMerit=Merit(b).CompareTo(Merit(a));
                    return byMerit!=0?byMerit:a.Index.CompareTo(b.Index);
                }
                local[id].Sort(Compare);
                bool placed=false;
                foreach(var s in local[id])
                {
                    int rank=s.Score>=78?3:s.Score>=60?2:1;
                    if(!TrySite(s,rank,true))continue;
                    placed=true;
                    break;
                }
                // A 16-cell sample may go to the county on the opposite bank.
                // Search the remaining interior before declaring a seat impossible.
                if(!placed&&recipe.version>=9)
                {
                    var interior=new List<Site>();
                    Rows(polygons[id],1,(z,left,right)=>{
                        if(z<8||z>=N-8)return;
                        for(int x=Math.Max(left,8);x<Math.Min(right,N-8);x++)
                        {
                            int i=z*N+x;
                            if(ownership[i]!=id||atlas.Water[i]!=0)continue;
                            var s=Evaluate(world,i,id);
                            if(s.Reason!=null)interior.Add(s);
                        }
                    });
                    interior.Sort(Compare);
                    foreach(var s in interior)
                    {
                        token.ThrowIfCancellationRequested();
                        if(!TrySite(s,1,true))continue;
                        placed=true;
                        break;
                    }
                }
                if(!placed)throw new InvalidOperationException($"No usable county seat in {recipe.Code}, county {id}.");
            }

            candidates.Sort((a,b)=>a.Score!=b.Score?b.Score.CompareTo(a.Score):a.Index.CompareTo(b.Index));
            // Strong, dispersed markets first. Sparse pockets can still
            // support independent villages away from the regional centers.
            foreach(var s in candidates)
            {
                token.ThrowIfCancellationRequested();
                if(Roll(s.Index,3)>Math.Clamp((s.Score-36)*.00034,.001,.018))continue;
                double draw=Roll(s.Index,4);
                int rank=s.Score>=72&&draw<.17?4:s.Score>=63&&draw<.42?3:s.Score>=54?2:1;
                TrySite(s,rank,false);
            }
            // Smaller communities follow productive hinterlands. Only the
            // first pass supplies anchors, so there is no recursive sprawl.
            int anchors=accepted.Count;
            foreach(var s in candidates)
            {
                token.ThrowIfCancellationRequested();
                if(Roll(s.Index,5)>.085||s.Score<35)continue;
                double distance=double.PositiveInfinity;
                for(int k=0;k<anchors;k++)distance=Math.Min(distance,Separation(s.Center,accepted[k].center));
                if(distance<1||distance>20)continue;
                int rank=distance>6&&s.Score>54&&Roll(s.Index,6)<.56?1:0;
                TrySite(s,rank,false);
            }

            double Separation(Point a,Point b)=>Math.Sqrt(Square(a.X-b.X)+Square(a.Z-b.Z))*Cell/Mile;
            bool TrySite(Site site,int rank,bool seat)
            {
                if(cityNames!=null&&accepted.Count>=cityNames.Length)return false;
                Point p=site.Center;
                double radius=Radius(Steps-1)*Scale[rank];
                double spacing=NearMiles[rank]+Roll(site.Index,7)*(FarMiles[rank]-NearMiles[rank]);
                foreach(var prior in accepted)
                {
                    double gap=Separation(prior.center,p);
                    if(gap<=(radius+Radius(Steps-1)*Scale[prior.rank])*Cell/Mile)return false;
                    if(!seat&&prior.rank==rank&&gap<spacing)return false;
                }
                var center=Metres(p).Point;
                if(!Clear(polygons[site.County],p,radius+.1)||!Usable(terrain,center,seat))return false;
                if(streets!=null&&!RegionalRoads.HasStarterStreet(streets,center))return false;
                var reason=site.Reason;
                JurisdictionMap.Vertex[] limits;
                if(commons!=null)
                {
                    if(!SurveyLimits(world,site,rank,seat,ref commons[site.County],out limits))return false;
                    if(!seat&&reason=="Frontier")reason="Gentle approach";
                }
                else limits=TraceCity(p,Scale[rank]);
                // Seats are allocated first. Give each site a distinct name without a retry loop.
                string name=cityNames!=null?cityNames[accepted.Count]:
                    seat?Cities[(recipe.seed+site.County*11)%Cities.Length]:LocalName(site,names);
                names.Add(name);
                borders.Add(new Border{points=limits});
                areas.Add(new Area{id=seat?"city-"+site.County:"site-"+site.Index,name=name,city=true,
                    countySeat=seat,countyId="county-"+site.County,settlementType=Classes[rank],siteReason=reason,
                    label=Metres(p),ring=new[]{borders.Count}});
                accepted.Add((p,rank));
                return true;
            }
        }

        static readonly string[] Roots={"Alder","Ash","Birch","Cedar","Clear","Coal","Cold","Cotton","Deer","East",
            "Fair","Fox","Glen","Green","Hazel","High","Iron","Lake","Lark","Maple","Mill","North","Oak","Pine",
            "Red","Ridge","Rose","Silver","South","Spring","Stone","Summit","West","White","Willow","Wolf"};
        static readonly string[] Endings={"dale","ton","ville","wood","field","crest","brook","hurst","view"," Hill",
            " Falls"," Grove"," Ridge"," Springs"," Heights"," Park"," Hollow"," Junction"," Creek"," Bend"};

        string LocalName(Site site,HashSet<string> taken)
        {
            string landmark=site.Reason switch
            {
                "River crossing"=>"ford","Sheltered harbor"=>" Bay","Valley pass"=>" Gap",
                "Freshwater bank"=>" Landing","Timber district"=>" Mill",_=>null
            };
            int total=Roots.Length*Endings.Length;
            int start=(int)(Draw(site.Index,8)%total);
            for(int i=0;i<total;i++)
            {
                int key=(start+i*37)%total;
                string root=Roots[key%Roots.Length];
                string ending=i==0&&landmark!=null?landmark:Endings[key/Roots.Length];
                if(ending.Trim().Equals(root,StringComparison.OrdinalIgnoreCase))continue;
                string name=root+ending;
                if(!taken.Contains(name))return name;
            }
            return "Station "+site.Index;
        }
    }
}
