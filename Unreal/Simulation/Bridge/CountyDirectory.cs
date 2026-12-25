using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Area=ProjectCounty.Foundation.JurisdictionMap.Area;
using Farm=ProjectCounty.Foundation.FarmSimulation.Farm;
using State=ProjectCounty.Foundation.StateSurvey.State;
using Totals=ProjectCounty.Foundation.GovernmentSurvey.Totals;

namespace ProjectCounty.Foundation;

public sealed partial class CountyController
{
    string LocationNames(MapPoint p)
    {
        var county=Map.Jurisdictions.CountyAt(p);
        var city=Map.Jurisdictions.CityAt(p);
        return $"{Map.World?.States?.StateFor(county)?.Name}|{county?.Name}|{Map.Towns.InArea(city?.Id)?.Name}";
    }

    // Send a page of links, not the whole world catalog. Stable IDs are resolved
    // against current municipal boundaries and physical addresses on every visit.
    sealed record DirectoryItem(string key,string name,string note="",string value="",string other="");
    const int DirectoryRows=7;

    Snapshot DirectoryQuery(Order order)
    {
        var result=new Snapshot{grid=3,heights=new float[9],water=new float[9],colors=new int[9],span=1,extent=1};
        try
        {
            Require(game!=null,"Open a county first.");
            if(censusMap!=Map){censusMap=Map;census=new GovernmentSurvey(Map);}
            result.extent=Map.ExtentMetres;
            result.seconds=game.Seconds;
            result.seed=Map.World?.Recipe.Code??"Cedar Coast";
            BuildDirectory(order,result);
        }
        catch(Exception e) when(e is not OutOfMemoryException)
        {
            result.ok=false;
            result.status=e.GetBaseException().Message;
        }
        return result;
    }

    void BuildDirectory(Order o,Snapshot result)
    {
        var catalog=Map.Jurisdictions;
        var states=Map.World?.States;
        var farms=Map.Farms.Farms;
        string key=o.kind??"",query=(o.name??"").Trim();
        var pin=inspection??game.Focus;
        var point=Bound(new(o.x,o.y));
        if(key=="county")key=catalog.CountyAt(point) is {} here?"area/"+here.Id:"government";
        if(key=="town")key=catalog.CityAt(point) is {} townSite?"area/"+townSite.Id:"cities";
        if(key=="farm")
        {
            var field=Map.Farms.PlotAt(point);
            key=field!=null?$"field/{field.Owner.Id}/{field.Record.id}":
                Map.Farms.At(point) is {} found?"farm/"+found.Id:"farms";
        }
        string[] path=key.Split('/');
        string id=path.ElementAtOrDefault(1);
        int.TryParse(id,out int number);
        int.TryParse(path.ElementAtOrDefault(2),out int sub);
        string title="Nation",group="Counties",layer="nation",column="Residents",tab="government";
        bool developed=false;
        var rows=new List<DirectoryItem>();
        var links=new List<DirectoryItem>();
        var facts=new List<string>();
        bool Match(string name)=>name?.Contains(query,StringComparison.OrdinalIgnoreCase)==true;
        bool ById(string value)=>query.Equals(value,StringComparison.OrdinalIgnoreCase);
        string Count(int count)=>count<0?"-":count.ToString("N0");
        static string Plural(int n,string one,string many)=>$"{n:N0} {(n==1?one:many)}";
        void Fact(string text)=>facts.Add(text);
        void Link(string route,string label)=>links.Add(new(route,label));
        void Focus(MapPoint p,double width,double tilt=78)
        {
            result.cx=p.X;result.cy=p.Z;
            result.span=Math.Clamp(width,64,result.extent);
            result.pitch=tilt;result.yaw=-90;
        }
        void Size(Totals t)
        {
            string density=t.Land<=0?"-":t.Density is >0 and <.01?"<0.01":t.Density.ToString(t.Density<1?"N2":"N1");
            string AreaSize(double value)=>value<1?$"{value*640:N2} ac":$"{value:N2} sq mi";
            Fact($"{t.Residents:N0} residents    /    {density} per land sq mi");
            Fact($"In cities   {t.Incorporated:N0}      Unincorporated   {t.Unincorporated:N0}");
            Fact("Land   "+AreaSize(t.Land));
            Fact("Water   "+AreaSize(t.Water));
        }
        void StateRow(State state)=>rows.Add(new("state/"+state.Id,state.Name,
            Plural(state.CountyCount,"county","counties"),Count(census.State(state).Residents)));
        void AreaRow(Area site,Area parent=null)
        {
            string note;
            int people;
            if(site.IsCity)
            {
                var town=Map.Towns.InArea(site.Id);
                note=(site.IsCountySeat?"County seat   /   ":"")+(town?.Stage??"Surveyed site");
                if(parent==null&&census.FoundingCounty(site) is {} county)note+="   /   "+county.Name;
                if(town?.Proposal!=null&&Session.CanManageCity(town))note=(town.Deferred?"Deferred   /   ":"Review   /   ")+note;
                people=town?.Residents??(parent==null?Map.Towns.SurveyedResidents(site.Id):-1);
                if(parent!=null&&town!=null)town.ResidentsByCounty.TryGetValue(parent.Id,out people);
            }
            else if(parent!=null)
            {
                var town=Map.Towns.InArea(parent.Id);
                note=town==null?"Site county":census.FoundingCounty(parent)?.Id==site.Id?"Founding county":"Within city limits";
                people=town==null?Map.Towns.SurveyedResidents(parent.Id):0;
                if(town!=null)town.ResidentsByCounty.TryGetValue(site.Id,out people);
            }
            else
            {
                note=catalog.SeatOf(site) is {} seat?"Seat   /   "+seat.Name:"County";
                people=census.County(site).Residents;
            }
            rows.Add(new("area/"+site.Id,site.Name,note,Count(people)));
        }
        bool Remote(Farm farm)=>Map.Roads.Roads.TryGetValue(farm.AccessRoad,out var road)&&
            (road.Road.farmConnector||Map.Roads.Roads.TryGetValue(road.Road.startRoadId,out var upstream)&&upstream.Road.farmConnector);
        void Addresses(Area county)
        {
            bool InCounty(MapPoint p)=>county==null||county.Contains(p)&&catalog.CountyAt(p)==county&&
                Map.Towns.InArea(catalog.CityAt(p)?.Id)==null;
            foreach(var farm in farms.Values)
                if(InCounty(farm.Home)&&Match($"Farm {farm.Id}"))
                    rows.Add(new("farm/"+farm.Id,$"Farm {farm.Id}","Farmhouse","3"));
            foreach(var lot in Map.Towns.RuralProperties)
                for(int i=0;i<lot.homes.Length;i++)
                {
                    string name=$"Rural home {lot.id}"+(lot.homes.Length>1?$"   /   {i+1}":"");
                    if(InCounty(lot.homes[i].Point)&&Match(name))
                        rows.Add(new($"home/{lot.id}/{i}",name,$"{lot.layout}   /   {lot.Acres:N2} ac","3"));
                }
        }
        void Address(MapPoint p,bool includeProperty)
        {
            var address=census.At(p);
            Fact("Local authority   /   "+(address.Authority??"Outside boundaries"));
            Fact("County services   /   "+(address.Provider??"None"));
            if(address.State is {} state)Link("state/"+state.Id,state.Name);
            if(address.County is {} county)
            {
                Link("area/"+county.Id,county.Name);
                if(catalog.SeatOf(county) is {} seat)Link("area/"+seat.Id,"Seat   /   "+seat.Name);
                if(address.City==null)Link("outside/"+county.Id,"Unincorporated land");
            }
            if(address.City is {} city)Link("area/"+city.Id,(address.Town==null?"Surveyed   /   ":"City   /   ")+city.Name);
            if(!includeProperty)return;
            Size(address.Town!=null?census.City(address.City):address.County!=null?census.County(address.County):census.Nation());
            if(Map.Farms.At(p) is {} farm)rows.Add(new("farm/"+farm.Id,$"Farm {farm.Id}","Holding and operator"));
            if(Map.Towns.RuralAt(p) is {} lot)
                for(int i=0;i<lot.homes.Length;i++)rows.Add(new($"home/{lot.id}/{i}",$"Rural home {lot.id}   /   {i+1}",lot.layout.ToString()));
        }
        // A government search reaches every state, county and settlement. The
        // property and farm directories filter their own address lists instead.
        if(query.Length>0&&path[0] is "government" or "state" or "area" or "local")
        {
            title="Government";group="Search results";layer="";
            if(states!=null)foreach(var s in states.Areas)if(Match(s.Name)||ById(s.Id))StateRow(s);
            foreach(var a in catalog.Areas)if(Match(a.Name)||ById(a.Id))AreaRow(a);
            rows=rows.OrderBy(r=>ById(r.name)?0:r.name.StartsWith(query,StringComparison.OrdinalIgnoreCase)?1:2)
                .ThenBy(r=>r.name,StringComparer.Ordinal).ToList();
            Fact("Search by place name or exact survey ID.");
        }
        else switch(path[0])
        {
            case "government":
                Focus(new(result.extent*.5,result.extent*.5),result.extent,89);
                Size(census.Nation());
                if(states!=null)
                {
                    group="States";
                    foreach(var s in states.Areas.OrderBy(s=>s.Name))StateRow(s);
                }
                else foreach(var a in catalog.Areas.Where(a=>!a.IsCity).OrderBy(a=>a.Name))AreaRow(a);
                break;
            case "state":
            {
                var state=states?.Areas.FirstOrDefault(s=>s.Id==id);
                Require(state!=null,"This state is no longer on the map.");
                title=state.Name;layer="state";
                var ring=state.Perimeter;
                double west=ring.Min(p=>p.X),east=ring.Max(p=>p.X),south=ring.Min(p=>p.Z),north=ring.Max(p=>p.Z);
                Focus(new((west+east)*.5,(south+north)*.5),Math.Max(east-west,north-south)*1.6,89);
                Size(census.State(state));Link("government","Nation");
                foreach(var a in catalog.Areas.Where(a=>!a.IsCity&&states.StateFor(a)==state).OrderBy(a=>a.Name))AreaRow(a);
                break;
            }
            case "area":case "outside":
            {
                var a=catalog.Find(id);
                bool outside=path[0]=="outside";
                Require(a!=null&&(!outside||!a.IsCity),"This jurisdiction is no longer available.");
                var town=a.IsCity?Map.Towns.InArea(a.Id):null;
                var county=a.IsCity?census.FoundingCounty(a):a;
                Focus(town?.Center??a.Label,Math.Max(600,Math.Max(a.maxX-a.minX,a.maxZ-a.minZ)*1.8),a.IsCity?76:89);
                Link("government","Nation");
                if(states?.StateFor(county) is {} st)Link("state/"+st.Id,st.Name);
                if((outside||a.IsCity)&&county!=null)Link("area/"+county.Id,county.Name);
                title=outside?"Unincorporated land":a.Name;
                layer=outside?"rural":a.IsCity?"city":"county";
                Size(outside?census.Unincorporated(a):a.IsCity?census.City(a):census.County(a));
                if(outside){tab="rural";group="Rural addresses";Addresses(a);break;}
                if(!a.IsCity)
                {
                    group="Settlements and rural land";
                    var seat=catalog.SeatOf(a);
                    if(seat!=null)AreaRow(seat,a);
                    rows.Add(new("outside/"+a.Id,"Unincorporated land","County government",Count(census.County(a).Unincorporated)));
                    foreach(var site in catalog.RelatedAreas(a).Where(s=>s.Id!=seat?.Id).OrderBy(s=>s.Name))AreaRow(site,a);
                    break;
                }
                tab="cities";group="Residents by county";
                Fact((a.IsCountySeat?"Permanent county seat   /   ":"")+(town?.Stage??"Surveyed site"));
                if(!string.IsNullOrEmpty(a.SettlementType))Fact($"Surveyed as {a.SettlementType}   /   {a.SiteReason}");
                if(town!=null)
                {
                    developed=true;
                    var homes=new int[4];
                    foreach(var home in town.Homes)homes[(int)home.type]++;
                    homes[0]+=town.RuralHouseholds;
                    Fact($"Houses   {homes[0]:N0}      Duplexes   {homes[1]:N0}");
                    Fact($"Apartments   {homes[2]:N0}      Towers   {homes[3]:N0}");
                    Fact($"Households   {town.HouseholdCount:N0}"+(town.EconomicGrowth?$"      Target   {town.HouseholdTarget:N0}":""));
                    Fact(Plural(town.Roads.Count,"road","roads")+"   /   "+Plural(town.PlannedStreets.Count,"planned street","planned streets"));
                    Fact(town.Restricted?"Expansion restricted":town.Claimed?"Council review":"Automatic expansion");
                    if(town.Proposal is {} proposal)Fact($"{(town.Deferred?"Deferred":"Pending")}   /   {Plural(proposal.Length,"parcel","parcels")}   /   {proposal.Sum(v=>v.Acres):N1} ac");
                    else if(!string.IsNullOrWhiteSpace(town.LastDecision.action))Fact(town.LastDecision.action);
                }
                else Fact("Use Found town in Cities to develop this site.");
                foreach(var c in catalog.RelatedAreas(a).OrderByDescending(c=>c.Id==county?.Id).ThenBy(c=>c.Name))AreaRow(c,a);
                break;
            }
            case "seats":
                title="Permanent county seats";tab="seats";group="County";column="County seat";layer="";
                Fact("Choose a county to see all settlements.");
                Fact("Choose a seat to see its survey and residents.");
                foreach(var a in Map.BaseJurisdictions.Areas.Where(a=>!a.IsCity).OrderBy(a=>a.Name))
                    if(Map.BaseJurisdictions.SeatOf(a) is {} seat&&(Match(a.Name)||Match(seat.Name)||ById(a.Id)||ById(seat.Id)))
                        rows.Add(new("area/"+a.Id,a.Name,a.Id,seat.Name,"area/"+seat.Id));
                break;
            case "cities":
                title="Developed settlements";tab="cities";group="Towns and cities";layer="";
                Fact(Plural(Map.Towns.Towns.Count,"municipality","municipalities"));
                Fact($"{Map.Towns.Towns.Values.Sum(t=>t.Residents):N0} residents within city limits");
                Link("seats","County seats");
                foreach(var town in Map.Towns.Towns.Values.OrderBy(t=>t.Name))
                    if(Match(town.Name)||ById(town.Limits.Id)||ById(town.Id.ToString()))AreaRow(town.Limits);
                break;
            case "rural":
                title="Rural properties";tab="rural";group="Homes and farmhouses";layer="";
                Fact(Plural(Map.Towns.RuralHomes,"rural home","rural homes")+"   /   "+Plural(farms.Count,"farmhouse","farmhouses"));
                Fact("Includes properties now inside city limits.");
                Addresses(null);
                break;
            case "farms":case "remote":
            {
                bool remote=key=="remote";
                tab="farms";title=remote?"Remote farms":"Regional farms";group="Holdings";column="Acres";layer="";
                Link(remote?"farms":"remote",remote?"All farms":"Remote farms");
                var holdings=farms.Values.Where(f=>!remote||Remote(f)).OrderBy(f=>f.Id).ToArray();
                Fact($"{Plural(holdings.Length,"farm","farms")}   /   {holdings.Sum(f=>f.HoldingAcres):N1} ac");
                Fact($"Wheat fields   {holdings.Sum(f=>f.WheatCount):N0}");
                Fact($"Pastures   {holdings.Sum(f=>f.PastureCount):N0}");
                Fact($"Orchards   {holdings.Sum(f=>f.OrchardCount):N0}");
                Fact($"Wooded plots   {holdings.Sum(f=>f.WoodlandCount):N0}");
                foreach(var f in holdings)
                {
                    string note=$"Operator {f.OperatorId}   /   "+(Remote(f)?"Remote access":Plural(f.Fields.Count,"field","fields"));
                    if(Match($"Farm {f.Id}")||Match(note))rows.Add(new("farm/"+f.Id,$"Farm {f.Id}",note,f.HoldingAcres.ToString("N1")));
                }
                break;
            }
            case "farm":case "field":
            {
                Require(farms.TryGetValue(number,out var farm),"This farm is no longer available.");
                bool field=path[0]=="field";
                var plot=field?farm.Fields.FirstOrDefault(f=>f.Record.id==sub):null;
                Require(!field||plot!=null,"Field changed. Reopen the farm.");
                tab="farms";layer="parcels";title=$"Farm {farm.Id}";group="Fields";column="Acres";
                var p=plot?.Center??farm.Home;
                double reach=0;
                foreach(var item in farm.Fields)
                {
                    if(!field||item==plot)foreach(var v in item.Outline)
                        reach=Math.Max(reach,Math.Max(Math.Abs(v.Point.X-p.X),Math.Abs(v.Point.Z-p.Z)));
                    if(Match($"{item.Record.land} {item.Record.id}"))
                        rows.Add(new($"field/{farm.Id}/{item.Record.id}",$"{item.Record.land} {item.Record.id}",
                            item==plot?"Selected field":"View field",item.Acres.ToString("N2")));
                }
                Focus(p,Math.Max(field?240:640,reach*3.5),74);
                if(field)Fact($"{plot.Record.land} {sub}   /   {plot.Acres:N2} ac");
                Fact($"Total land   {farm.HoldingAcres:N1} ac");
                void Use(FarmLand kind,int count)=>Fact($"{kind}   {count:N0}   /   {farm.Area(kind):N1} ac");
                Use(FarmLand.Wheat,farm.WheatCount);Use(FarmLand.Pasture,farm.PastureCount);
                Use(FarmLand.Orchard,farm.OrchardCount);Use(FarmLand.Woodland,farm.WoodlandCount);
                Fact($"Yard and verge   {farm.YardAcres+farm.Area(FarmLand.Verge):N2} ac");
                var access=Map.Farms.AccessFor(farm);
                string road=!access.YardConnected?"No road access":Remote(farm)?"Gravel connector":"Road access";
                Fact($"{road}   /   {access.Reachable} of {access.Working} plots reached");
                Fact($"Operator {farm.OperatorId}   /   "+Plural(farms.Values.Count(f=>f.OperatorId==farm.OperatorId),"farm","farms"));
                Address(p,false);
                break;
            }
            case "home":
            {
                var lot=Map.Towns.RuralProperties.FirstOrDefault(l=>l.id==number);
                Require(lot!=null&&(uint)sub<lot.homes.Length,"This rural home is no longer available.");
                var home=lot.homes[sub];
                title=$"Rural home {number}"+(lot.homes.Length>1?$"   /   {sub+1}":"");
                tab="rural";layer="government";group="On this property";
                Focus(home.Point,350,66);
                Fact($"{lot.layout}   /   {lot.Acres:N2} ac   /   "+Plural(lot.homes.Length,"home","homes"));
                Fact($"Road {home.parcel.roadId}   /   {lot.lanes[sub].width:N1} m driveway");
                Address(home.Point,false);
                for(int i=0;i<lot.homes.Length;i++)rows.Add(new($"home/{lot.id}/{i}",$"Residence {i+1}",$"Road {lot.homes[i].parcel.roadId}","3"));
                break;
            }
            case "local":
                title=inspection.HasValue?"Pinned address":"Map center";layer="government";group="Properties";column="";
                Focus(pin,Math.Min(1400,game.Span),66);
                if(Map.Suitability.At(pin.X,pin.Z).Wet)Fact("Water at site.");
                else Address(pin,true);
                break;
            default:throw new InvalidOperationException("Directory entry unavailable.");
        }
        int pages=Math.Max(1,(rows.Count+DirectoryRows-1)/DirectoryRows);
        int page=Math.Clamp((int)o.value,0,pages-1);
        result.detail=JsonSerializer.Serialize(new {title,group,layer,column,tab,page,pages,developed,count=rows.Count,
            facts,links,rows=rows.Skip(page*DirectoryRows).Take(DirectoryRows)});
    }
}
