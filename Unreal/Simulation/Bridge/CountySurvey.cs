using System;
using System.Linq;

namespace ProjectCounty.Foundation;

public sealed partial class CountyController
{
    TerrainMap censusMap;
    GovernmentSurvey census;
    (int[] terrain,int population,int jobs,int farms,int water,int companies,int phases) heatKey;
    int[] heatColors;
    static readonly int[] ScoreRamp=[0xdd304f,0xff7f26,0xffde4b,0x65ef8b,0x00cae2];

    bool SurveyLayer(Snapshot s,Window view,string mode)
    {
        var point=inspection??game.Focus;
        string lead=inspection.HasValue?"Pin":"Map center";
        if(censusMap!=Map)
        {
            censusMap=Map;
            census=new GovernmentSurvey(Map);
        }
        if(mode is "government" or "city" or "state" or "nation" or "county" or "rural")
        {
            s.detail=lead+" | "+CensusReport(point,mode);
            return true;
        }
        if(mode is "pressure" or "neighborhoods" or "subdivisions" or "arterials" or "widening" or "streets")
        {
            if(mode!="streets"||inspection.HasValue||string.IsNullOrEmpty(lastDetail))
                s.detail=lead+" | "+GrowthSurvey(s,view,point,mode);
            return true;
        }
        var key=(colors,s.population,s.jobs,s.farms,game.WaterRevision,Map.Towns.Workplaces.Count,Map.Towns.PhaseRevision);
        if(mode is "roadnet" or "structures" or "depth" or "shoreline" or "phases" or "parcels")
        {
            if(mode is "phases" or "depth" or "shoreline")
            {
                if(heatKey!=key)
                {
                    heatColors=DiagnosticColors(view,s,mode);
                    heatKey=key;
                }
                s.colors=heatColors;
            }
            s.detail=lead+" | "+DiagnosticReport(s,view,point,mode);
            return true;
        }
        int dash=mode.IndexOf('-');
        string basis=dash<0?"":mode[(dash+1)..];
        if(!Enum.TryParse<LandUse>(dash<0?mode:mode[..dash],true,out var use)||!Enum.IsDefined(use))
            return false;

        // Limit each update to the current view. Reuse the actual simulation's
        // employers, occupied homes and productive farms for area demand.
        var sources=AreaInfluence.Sources(Map,use).Where(a=>view.Contains(a.Point,a.Radius)).ToArray();
        if(key!=heatKey)
        {
            heatColors=HeatMap(view,s,use,basis,sources);
            heatKey=key;
        }
        s.colors=heatColors;
        if(!view.Contains(point))sources=AreaInfluence.Sources(Map,use).ToArray();
        var site=Map.Suitability.At(point.X,point.Z);
        int property=site.Score(use);
        int area=AreaScore(point,use,site,sources);
        int combined=Combine(area,property);
        var access=site.Access;
        string terrain=site.Wet?"Water":site.Buildable?"Suitable grade and drainage":"Terrain constraint";
        string factors=use switch
        {
            LandUse.Agriculture=>$"Soil {site.Fertility}/100 | {site.ConnectedAcres:N1} connected acres",
            LandUse.Housing=>$"Road access {access.Road:P0} | Job access {access.Jobs:P0}",
            LandUse.Commerce=>$"Customers {access.Customers:P0} | Traffic {access.Traffic:P0} | Center {access.Center:P0}",
            LandUse.Industry=>$"Freight {access.Freight:P0} | Materials {access.Materials:P0}",
            LandUse.Settlement=>$"Water supply {site.FreshWater:P0} | Road access {access.Road:P0}",
            _=>$"Road access {access.Road:P0} | {site.ConnectedAcres:N1} connected acres"
        };
        s.detail=$"{lead} | {use} | Combined {combined}/100 | Area {area} | Site {property} | {terrain} | "+
            $"{site.Grade:N1}% grade | Drainage {site.Drainage:P0} | {factors}";
        return true;
    }

    static int Combine(int area,int site)=>(65*area+35*site+50)/100;

    int AreaScore(MapPoint point,LandUse use,SiteSurvey site,AreaInfluence[] sources)
    {
        if(site.Wet)return 0;
        var region=Map.World?.Survey;
        int baseline=site.Score(use);
        if(region!=null)
        {
            int index=region.Index(point.X,point.Z);
            var cell=region.CellAt(index%WorldAtlas.Size,index/WorldAtlas.Size);
            // Retain the dry property estimate when a coarse coastal cell is wet.
            if(!cell.Wet)
            {
                baseline=cell.Score(use);
                if(use!=LandUse.Agriculture&&baseline<100&&Map.Roads.Roads.Count>0)
                    baseline+=(int)Math.Round((100-baseline)*FrontageGain(point,region,use));
            }
        }
        double demand=0;
        foreach(var influence in sources)
        {
            double x=point.X-influence.Point.X,z=point.Z-influence.Point.Z;
            double d2=x*x+z*z;
            if(d2>=influence.Radius*influence.Radius)continue;
            double t=1-Math.Sqrt(d2)/influence.Radius;
            demand+=influence.Strength*t*t*(3-2*t);
        }
        return (int)Math.Round(baseline+(100-baseline)*demand/(1+demand));
    }

    // SurveyActivity's normalized tent filter, evaluated on demand at world-
    // aligned samples. A highway or a bridge alone cannot provide frontage.
    double FrontageGain(MapPoint point,RegionalSurvey region,LandUse use)
    {
        const int radius=4;
        const double pitch=4*TerrainMap.Spacing;
        double x=point.X/pitch-.5,z=point.Z/pitch-.5;
        double total=0;
        for(int j=(int)Math.Floor(z)-radius+1;j<=z+radius;j++)
        for(int i=(int)Math.Floor(x)-radius+1;i<=x+radius;i++)
        {
            if(i<0||j<0)continue;
            var sample=new MapPoint((i+.5)*pitch,(j+.5)*pitch);
            if(sample.X>Map.ExtentMetres||sample.Z>Map.ExtentMetres)continue;
            var access=Map.Suitability.AccessAt(sample);
            if(access.Road<=0)continue;
            int index=region.Index(sample.X,sample.Z);
            int u=index%WorldAtlas.Size,v=index/WorldAtlas.Size;
            var cell=region.CellAt(u,v);
            int Estimate(SiteAccess a)=>(cell.Wet?new SiteSurvey(false,0,50,0,1,false,0,1,a):region.CellAt(u,v,a)).Score(use);
            int baseline=Estimate(default),gain=Estimate(access)-baseline;
            if(gain<=0)continue;
            total+=gain*(radius-Math.Abs(x-i))*(radius-Math.Abs(z-j))/(100-baseline);
        }
        return total/(radius*radius*radius*radius);
    }

    // Full site surveys check a 7x7 footprint. Sample a preview lattice and
    // interpolate scores, never the pinned reading or the game's placement rules.
    int[] HeatMap(Window view,Snapshot s,LandUse use,string basis,AreaInfluence[] sources)
    {
        int n=s.grid,side=Math.Min(25,n);
        var scores=new int[side*side];
        var batch=new LandSuitability.SurveyBatch();
        for(int j=0;j<side;j++)
        for(int i=0;i<side;i++)
        {
            double x=Math.Clamp(view.West+s.span*i/(side-1),0,Map.ExtentMetres);
            double z=Math.Clamp(view.South+s.span*j/(side-1),0,Map.ExtentMetres);
            var site=Map.Suitability.At(x,z,batch);
            int property=site.Score(use);
            int area=basis=="site"?0:AreaScore(new MapPoint(x,z),use,site,sources);
            scores[j*side+i]=basis switch {"site"=>property,"area"=>area,_=>Combine(area,property)};
        }
        var pixels=new int[n*n];
        for(int j=0;j<n;j++)
        for(int i=0;i<n;i++)
        {
            int at=j*n+i;
            if(water[at]>heights[at]){pixels[at]=0x48849d;continue;}
            double x=(double)i*(side-1)/(n-1),z=(double)j*(side-1)/(n-1);
            int a=Math.Min((int)x,side-2),b=Math.Min((int)z,side-2);
            double Row(int k)=>scores[k]*(1-(x-a))+scores[k+1]*(x-a);
            double score=Row(b*side+a)*(1-(z-b))+Row((b+1)*side+a)*(z-b);
            double t=Math.Clamp(score*.04,0,4);
            int stop=Math.Min((int)t,3);
            pixels[at]=Blend(s.colors[at],Blend(ScoreRamp[stop],ScoreRamp[stop+1],t-stop),.5);
        }
        return pixels;
    }

    int GovernmentColor(MapPoint point,string mode)
    {
        var county=Map.Jurisdictions.CountyAt(point);
        if(mode=="nation")return county==null?0x889991:0x6eaf91;
        string key=county?.Id;
        bool highlight=false;
        if(mode=="state")key=Map.World?.States?.StateFor(county)?.Id;
        else
        {
            var city=Map.Jurisdictions.CityAt(point);
            bool incorporated=city!=null&&Map.Towns.InArea(city.Id)!=null;
            if(mode=="rural"&&incorporated)return 0x777877;
            if(mode=="city"&&city==null)return 0x878e82;
            if(mode=="city"||mode=="county"&&city!=null||mode=="government"&&incorporated)
            {
                key=city.Id;
                highlight=incorporated;
            }
        }
        if(key==null)return 0x889991;
        int hash=17;
        foreach(char c in key)hash=unchecked(hash*31+c);
        return Blend((int)(Hash(hash,11)&0xffffff),highlight?0xffce70:0xf4edd2,.40);
    }

    string CensusReport(MapPoint point,string mode)
    {
        var address=census.At(point);
        string county=address.County?.Name??"Outside any county";
        string seat=Map.Jurisdictions.SeatOf(address.County)?.Name??"None";
        string place=address.Town?.Name??"Unincorporated";
        static string Count(GovernmentSurvey.Totals t)=>
            $"{t.Residents:N0} residents | {t.Incorporated:N0} incorporated | {t.Unincorporated:N0} outside towns | "+
            $"{t.Land:N1} sq mi land | {t.Water:N1} sq mi water | {t.Density:N1} people/sq mi";
        switch(mode)
        {
            case "nation":
                return $"Nation | {Map.Jurisdictions.Areas.Count(a=>!a.IsCity):N0} counties | "+Count(census.Nation());
            case "state":
                return address.State==null?"No state at this location. State boundaries are available on generated maps.":
                    $"{address.State.Name} | {address.State.CountyCount} counties | "+Count(census.State(address.State));
            case "county":
                return address.County==null?county:$"{county} | Seat {seat} | "+Count(census.County(address.County));
            case "city":
                if(address.City==null)return $"{county} | No municipal boundary here.";
                return $"{address.City.Name} | {(address.Town==null?"Surveyed, unincorporated":"Incorporated")} | "+
                    $"Founding county {census.FoundingCounty(address.City)?.Name??"None"} | "+Count(census.City(address.City));
            case "rural":
                return address.County==null?county:$"{county} | Outside incorporated limits | "+Count(census.Unincorporated(address.County));
            default:
                return $"{place} | {county} | Local authority {address.Authority??"None"} | County services {address.Provider??"None"} | "+
                    $"Seat {seat} | State {address.State?.Name??"None"}";
        }
    }
}
