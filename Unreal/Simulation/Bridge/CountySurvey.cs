using System;
using System.Linq;
using System.Threading.Tasks;

namespace ProjectCounty.Foundation;

public sealed partial class CountyController
{
    TerrainMap censusMap;
    GovernmentSurvey census;
    (int[] terrain,int population,int jobs,int farms,int water,int companies,int phases,string mode) heatKey;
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
        var key=(colors,s.population,s.jobs,s.farms,game.WaterRevision,Map.Towns.Workplaces.Count,Map.Towns.PhaseRevision,mode);
        if(mode is "roadnet" or "structures" or "depth" or "shoreline" or "phases" or "parcels")
        {
            if(mode is "depth" or "shoreline")
            {
                if(heatKey!=key)
                {
                    heatColors=DiagnosticColors(s,mode);
                    heatKey=key;
                }
                s.colors=heatColors;
            }
            s.detail=lead+" | "+DiagnosticReport(s,view,point,mode);
            return mode!="phases";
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
        s.analysis=heatColors;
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

    // Blend regional scores between cell centers. Exclude submerged cells
    // so that a coarse coastline cannot impose square patches on dry land.
    static int RegionalScore(RegionalSurvey region,LandUse use,double x,double z,int fallback)
    {
        const int size=WorldAtlas.Size;
        x=Math.Clamp(x-.5,0,size-1);z=Math.Clamp(z-.5,0,size-1);
        int i=Math.Min((int)x,size-2),j=Math.Min((int)z,size-2);
        double a=x-i,b=z-j;
        double sum=0,weight=0;
        void Add(int u,int v,double w)
        {
            var cell=region.CellAt(u,v);
            if(cell.Wet)return;
            sum+=w*cell.Score(use);
            weight+=w;
        }
        Add(i,j,(1-a)*(1-b));Add(i+1,j,a*(1-b));
        Add(i,j+1,(1-a)*b);Add(i+1,j+1,a*b);
        return (int)Math.Round(sum+(1-weight)*fallback);
    }

    // Grade, soil and regional scores are available across the entire visible
    // mesh. Only interpolate the correction from expensive footprint walks,
    // route searches and demand queries. Pinned readings still run every test.
    int[] HeatMap(Window view,Snapshot s,LandUse use,string basis,AreaInfluence[] sources)
    {
        int grid=s.grid,n=tileLab!=null?Math.Max(505,grid):grid;
        double pitch=s.span/(n-1),step=s.span/(grid-1),scale=(grid-1.0)/(n-1);
        int Grid(int i)=>(int)Math.Round(i*scale);
        int Ground(int i,int j)=>Grid(j)*grid+Grid(i);
        var region=Map.World?.Survey;
        int stride=Math.Max(1,(int)Math.Round(TerrainMap.Spacing/step));
        float gradeScale=(float)(100/(stride*step));
        int Score(int area,int property)=>basis switch {"site"=>property,"area"=>area,_=>Combine(area,property)};
        var pixels=new int[n*n];
        void RowScores(int j,LabTerrainPoint[] row)
        {
            double z=view.South+j*pitch;
            if(row!=null)tileLab.SampleRow(view.West,z,pitch,pitch>18?pitch:0,row);
            for(int i=0;i<n;i++)
            {
                int x=Grid(i),y=Grid(j),at=y*grid+x;
                float h=heights[at];
                if(water[at]>h)continue;
                var p=new MapPoint(view.West+i*pitch,z);
                int cell=region?.Index(p.X,p.Z)??0;
                float east=Math.Max(Math.Abs(heights[at-Math.Min(stride,x)]-h),
                    Math.Abs(heights[at+Math.Min(stride,grid-1-x)]-h));
                float north=Math.Max(Math.Abs(heights[at-Math.Min(stride,y)*grid]-h),
                    Math.Abs(heights[at+Math.Min(stride,grid-1-y)*grid]-h));
                float grade=MathF.Sqrt(east*east+north*north)*gradeScale;
                var sample=row?[i]??labPoints?[at];
                if(sample.HasValue&&step>TerrainMap.Spacing&&h==labPoints[at].Ground)
                    grade=Math.Max(grade,100*sample.Value.Slope);
                float soil=sample.HasValue?100*sample.Value.Fertility:Map.Fertility(p);
                var site=new SiteSurvey(false,grade,(int)MathF.Round(soil),region?.Fresh(cell)??0,
                    region?.Drainage(cell)??1,region?.Harbor(cell)??false,0,.5f+.5f*(region?.Room(cell)??1),default);
                int property=site.Score(use);
                int local=region==null||basis=="site"?property:
                    RegionalScore(region,use,p.X/Map.Atlas.CellSize,p.Z/Map.Atlas.CellSize,property);
                pixels[j*n+i]=Score(local,property);
            }
        }
        if(tileLab==null)for(int j=0;j<n;j++)RowScores(j,null);
        else Parallel.For(0,n,new ParallelOptions{MaxDegreeOfParallelism=8},()=>grid==n?null:new LabTerrainPoint[n],
            (j,_,row)=>{RowScores(j,row);return row;},_=>{});

        // Align the reference samples to actual vertices. Water contributes
        // no correction to nearby dry land, including narrow peninsulas.
        int side=Math.Min(25,n);
        var correction=new int[side*side];
        var batch=new LandSuitability.SurveyBatch();
        for(int j=0;j<side;j++)
        for(int i=0;i<side;i++)
        {
            int u=(int)Math.Round((double)i*(n-1)/(side-1)),v=(int)Math.Round((double)j*(n-1)/(side-1));
            int at=Ground(u,v);
            if(water[at]>heights[at])continue;
            var p=Bound(new(view.West+u*pitch,view.South+v*pitch));
            var site=Map.Suitability.At(p.X,p.Z,batch);
            if(site.Wet)continue;
            int area=basis=="site"?0:AreaScore(p,use,site,sources);
            correction[j*side+i]=Score(area,site.Score(use))-pixels[v*n+u];
        }
        // At continental scales an isolated driveway must not boost the
        // scores of every parcel for kilometres around it.
        double influence=Math.Min(1,2*RoadNetwork.MaximumFootprint*(side-1)/s.span);
        for(int j=0;j<n;j++)
        for(int i=0;i<n;i++)
        {
            int at=j*n+i;
            int ground=Ground(i,j);
            if(water[ground]>heights[ground])continue;
            double x=(double)i*(side-1)/(n-1),z=(double)j*(side-1)/(n-1);
            int a=Math.Min((int)x,side-2),b=Math.Min((int)z,side-2);
            double Row(int k)=>correction[k]*(1-(x-a))+correction[k+1]*(x-a);
            double score=pixels[at]+influence*(Row(b*side+a)*(1-(z-b))+Row((b+1)*side+a)*(z-b));
            double t=Math.Clamp(score*.04,0,4);
            int stop=Math.Min((int)t,3);
            pixels[at]=(117<<24)|Blend(ScoreRamp[stop],ScoreRamp[stop+1],t-stop);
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
