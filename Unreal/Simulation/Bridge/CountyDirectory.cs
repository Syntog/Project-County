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
        var state=Map.World?.States?.StateFor(county);
        return $"{state?.Name}|{county?.Name}|{Map.Towns.InArea(city?.Id)?.Name??city?.Name}|{state?.Id}|{(city?.IsCountySeat==true?1:0)}";
    }

    // Send a page of links, not the whole world catalog. Stable IDs are resolved
    // against current municipal boundaries and physical addresses on every visit.
    sealed record DirectoryItem(string key,string name,string note="",string value="",string other="");
    const int DirectoryRows=7;

    Snapshot SidebarQuery(Order o)=>DirectoryQuery(o,true);

    Snapshot DirectoryQuery(Order order,bool sidebar=false)
    {
        var result=new Snapshot{grid=3,heights=new float[9],water=new float[9],colors=new int[9],span=1,extent=1};
        try
        {
            Require(game!=null,"Open a county first.");
            if(censusMap!=Map){censusMap=Map;census=new GovernmentSurvey(Map);}
            result.extent=Map.ExtentMetres;
            result.seconds=game.Seconds;
            result.seed=Map.World?.Recipe.Code??"Cedar Coast";
            if(sidebar)BuildSidebar(order,result);
            else BuildDirectory(order,result);
        }
        catch(Exception e) when(e is not OutOfMemoryException)
        {
            result.ok=false;
            result.status=e.GetBaseException().Message;
        }
        return result;
    }

    static void PopulationFields(Dictionary<string,string> fields,Totals t)
    {
        fields["residents"]=t.Residents.ToString("N0");
        fields["density"]=t.Land<=0?"-":t.Density is >0 and <.01?"<0.01":t.Density.ToString(t.Density is >0 and <1?"N2":"N1");
        fields["incorporated"]=t.Incorporated.ToString("N0");
        fields["rural"]=t.Unincorporated.ToString("N0");
        fields["percent"]=(t.Residents>0?100L*t.Incorporated/t.Residents:0).ToString();
        string AreaSize(double n)=>t.Land+t.Water<1?$"{n*640:N1} ac":$"{n:N1} sq mi";
        fields["land"]=AreaSize(t.Land);
        fields["water"]=AreaSize(t.Water);
    }

    bool Remote(Farm farm)=>Map.Roads.Roads.TryGetValue(farm.AccessRoad,out var road)&&
        (road.Road.farmConnector||Map.Roads.Roads.TryGetValue(road.Road.startRoadId,out var upstream)&&upstream.Road.farmConnector);

    // Pointer and pin reads never replace the visible world, change the camera
    // or claim the live simulation's pinned inspection.
    void BuildSidebar(Order o,Snapshot result)
    {
        var p=Bound(new(o.x,o.y));
        result.name=o.kind;
        result.cx=p.X;result.cy=p.Z;
        var values=new Dictionary<string,string>();
        var rows=new List<DirectoryItem>();
        int pages=1,page=0;
        if(o.kind is "land" or "address")
        {
            var site=Map.Suitability.At(p.X,p.Z);
            var address=site.Wet?default:census.At(p);
            values["status"]=site.Wet?"Water at site":site.Buildable?"Buildable ground":"Limited building potential";
            values["policy"]=Map.ConversionPolicy==LandConversion.Organic?"Organic growth":"Unrestricted conversion";
            values["place"]=address.Town!=null?"Within city limits":address.City!=null?"Surveyed site":
                address.County!=null?"Unincorporated":"";
            values["authority"]=address.Authority??(site.Wet?"Water at site":"Outside local boundaries");
            values["provider"]=address.Provider??"-";
            if(o.kind=="address")
            {
                void Link(string label,string name,string key)=>rows.Add(new(key??"",label,"",name??"-"));
                var seat=Map.Jurisdictions.SeatOf(address.County);
                Link("State",address.State?.Name,address.State!=null?"state/"+address.State.Id:null);
                Link("County",address.County?.Name,address.County!=null?"area/"+address.County.Id:null);
                Link("County seat",seat?.Name,seat!=null?"area/"+seat.Id:null);
                if(address.City!=null)Link(address.Town!=null?"City":"Surveyed site",address.City.Name,"area/"+address.City.Id);
                else if(address.County!=null)Link("City","Unincorporated","outside/"+address.County.Id);
                else Link("City",null,null);
                values["scope"]=address.Town!=null?"CITY":address.County!=null?"COUNTY":"NATIONAL";
                PopulationFields(values,address.Town!=null?census.City(address.City):address.County!=null?census.County(address.County):census.Nation());
            }
            else if(!site.Wet)
            {
                values["grade"]=$"{site.Grade:0.0}%";
                values["soil"]=site.Fertility.ToString();
                values["drainage"]=site.Drainage.ToString("P0");
                values["connected"]=$"{site.ConnectedAcres:N1} ac";
                values["road"]=site.Access.Road.ToString("P0");
                values["jobs"]=site.Access.Jobs.ToString("P0");
                for(int i=0;i<6;i++)values["score"+i]=site.Score((LandUse)i).ToString();
                var use=(LandUse)Math.Clamp((int)o.value,0,5);
                int area=AreaScore(p,use,site,AreaInfluence.Sources(Map,use).ToArray());
                int property=site.Score(use);
                values["use"]=((int)use).ToString();
                values["area"]=area.ToString();
                values["property"]=property.ToString();
                values["combined"]=Combine(area,property).ToString();
            }
        }
        else if(o.kind is "cities" or "seats")
        {
            bool seats=o.kind=="seats";
            values["hasSeats"]=Map.World!=null?"1":"0";
            if(seats)
            {
                foreach(var county in Map.BaseJurisdictions.Areas.Where(a=>!a.IsCity).OrderBy(a=>a.Name))
                    if(Map.BaseJurisdictions.SeatOf(county) is {} seat)
                        rows.Add(new("area/"+county.Id,county.Name,"",seat.Name,"area/"+seat.Id));
            }
            else
            {
                var local=Map.Towns.EconomyAt(p);
                values["score"]=local.Score.ToString();
                values["farms"]=local.Farms.ToString("N0");
                values["processors"]=(local.Factories+local.Plazas).ToString("N0");
                values["groceries"]=local.Groceries.ToString("N0");
                values["homes"]=$"{local.Households:N0} "+(local.Households==1?"household":"households");
                values["sales"]=$"Jobs {local.Jobs:N0}   |   Sales ${local.MonthlySales:N0}/mo";
                values["trade"]=$"Wages ${local.MonthlyPayroll:N0}/mo    Local {local.LocalGoods:N0}    Imports {local.ImportedGoods:N0}    Exports {local.ExportedGoods:N0}";
                foreach(var town in Map.Towns.Towns.Values)
                    rows.Add(new("area/"+town.Limits.Id,town.Name,town.Stage,town.Residents.ToString("N0")));
            }
            int size=seats?9:4;
            pages=Math.Max(1,(rows.Count+size-1)/size);
            page=Math.Clamp((int)o.value,0,pages-1);
            rows=rows.Skip(page*size).Take(size).ToList();
        }
        else if(o.kind is "farm" or "next" or "remote" or "summary")
        {
            var farms=Map.Farms.Farms;
            var field=o.kind=="farm"?Map.Farms.PlotAt(p):null;
            Farm farm=field?.Owner??(o.kind=="farm"?Map.Farms.At(p):null);
            if(o.kind is "next" or "remote")
            {
                bool remote=o.kind=="remote";
                farm=farms.Values.Where(f=>!remote||Remote(f)).OrderBy(f=>f.Id<=o.value).ThenBy(f=>f.Id).FirstOrDefault();
                Require(farm!=null,remote?"No farms with remote access roads yet.":"No farms in the region yet.");
            }
            void Row(string key,string label,string value)=>rows.Add(new(key,label,"",value));
            if(farm==null)
            {
                Row("farms","Farms",farms.Count.ToString("N0"));
                Row("land","Total land",$"{farms.Values.Sum(f=>f.HoldingAcres):N1} ac");
                Row("wheat","Wheat fields",farms.Values.Sum(f=>f.WheatCount).ToString("N0"));
                Row("pasture","Pastures",farms.Values.Sum(f=>f.PastureCount).ToString("N0"));
                Row("orchard","Orchards",farms.Values.Sum(f=>f.OrchardCount).ToString("N0"));
                Row("woodland","Wooded plots",farms.Values.Sum(f=>f.WoodlandCount).ToString("N0"));
            }
            else
            {
                values["farm"]=farm.Id.ToString();
                values["operator"]=farm.OperatorId.ToString();
                var access=Map.Farms.AccessFor(farm);
                int group=farms.Values.Count(f=>f.OperatorId==farm.OperatorId);
                values["size"]=group.ToString();
                Row("land","Total land",$"{farm.HoldingAcres:N1} ac");
                void Use(FarmLand kind,int n)=>Row("field",$"{kind}    {n:N0}",$"{farm.Area(kind):N1} ac");
                Use(FarmLand.Wheat,farm.WheatCount);Use(FarmLand.Pasture,farm.PastureCount);
                Use(FarmLand.Orchard,farm.OrchardCount);Use(FarmLand.Woodland,farm.WoodlandCount);
                Row("yard","Yard and verge",$"{farm.YardAcres+farm.Area(FarmLand.Verge):N2} ac");
                Row(access.Complete?"ok":"limited",access.YardConnected?Remote(farm)?"Gravel connector":"Road access":"No road access",
                    $"{access.Reachable} / {access.Working} plots reached");
                Row("operator",group==1?"Operator":$"Operator   {group} farms",$"Farm {farm.OperatorId}");
                if(field==null)Row("select","Select a field","Click on the map");
                else{Row("selected",$"{field.Record.land} {field.Record.id}",$"{field.Acres:N1} ac");values["field"]=field.Record.id.ToString();}
                var pin=field?.Center??farm.Home;
                values["authority"]=census.At(pin).Authority??"Outside boundaries";
                result.cx=pin.X;result.cy=pin.Z;
                double reach=0;
                foreach(var plot in farm.Fields)foreach(var vertex in plot.Outline)
                    reach=Math.Max(reach,Math.Max(Math.Abs(vertex.Point.X-pin.X),Math.Abs(vertex.Point.Z-pin.Z)));
                result.span=Math.Clamp(reach*3.5,640,result.extent);
            }
        }
        else throw new ArgumentException("Unknown inspector.");
        result.detail=JsonSerializer.Serialize(new {values,rows,pages,page});
    }

    void BuildDirectory(Order o,Snapshot result)
    {
        var catalog=Map.Jurisdictions;
        var states=Map.World?.States;
        var farms=Map.Farms.Farms;
        string key=o.kind??"",query=(o.name??"").Trim();
        bool compact=key.StartsWith("gov/",StringComparison.Ordinal);
        if(compact)key=key[4..];
        var stats=new Dictionary<string,string>();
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
            PopulationFields(stats,t);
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
                if(town?.Proposal!=null&&Session.CanManageCity(town))note="Survey   /   "+note;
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
                    stats["cityId"]=a.Id;
                    stats["householdTarget"]=town.HouseholdTarget.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    stats["canSetTarget"]=Session.IsGuest?"0":"1";
                    var homes=new int[4];
                    foreach(var home in town.Homes)homes[(int)home.type]++;
                    homes[0]+=town.RuralHouseholds;
                    Fact($"Houses   {homes[0]:N0}      Duplexes   {homes[1]:N0}");
                    Fact($"Apartments   {homes[2]:N0}      Towers   {homes[3]:N0}");
                    Fact($"Households   {town.HouseholdCount:N0}      Target   {town.HouseholdTarget:N0}");
                    Fact(Plural(town.Roads.Count,"road","roads")+"   /   "+Plural(town.PlannedStreets.Count,"planned street","planned streets"));
                    Fact("City limits expand automatically");
                    if(town.Proposal is {} proposal)Fact($"Optional survey   /   {Plural(proposal.Length,"parcel","parcels")}   /   {proposal.Sum(v=>v.Acres):N1} ac");
                    else if(!string.IsNullOrWhiteSpace(town.LastDecision.action))Fact(town.LastDecision.action);
                }
                else Fact("Use Place city in Cities to develop this site.");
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
        int size=compact?(query.Length>0?9:5):developed?4:DirectoryRows;
        int pages=Math.Max(1,(rows.Count+size-1)/size);
        int page=Math.Clamp((int)o.value,0,pages-1);
        result.detail=JsonSerializer.Serialize(new {title,group,layer,column,tab,page,pages,developed,count=rows.Count,
            facts,links,stats,rows=rows.Skip(page*size).Take(size)});
    }
}
