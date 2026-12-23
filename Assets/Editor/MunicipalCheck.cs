using System;
using System.IO;
using System.Linq;
using System.Threading;
using Clipper2Lib;
using ProjectCounty.Foundation;
using UnityEditor;
using UnityEngine;
using Area=ProjectCounty.Foundation.JurisdictionMap.Area;
using Town=ProjectCounty.Foundation.TownSimulation.Town;
using Vertex=ProjectCounty.Foundation.JurisdictionMap.Vertex;

public static class MunicipalCheck
{
    [MenuItem("Project County/Verify Municipal Growth and Annexation")]
    public static void Verify()
    {
        var bands=new (int low,string label)[]{
            (1,"Homestead"),(25,"Hamlet"),(150,"Village"),(500,"Small town"),
            (2000,"Town"),(5000,"Large town"),(10000,"Small city"),(25000,"City"),
            (100000,"Large city"),(250000,"Major city"),(1000000,"Metropolis"),(5000000,"Megacity")};
        for(int i=0;i<bands.Length;i++)
        {
            var (low,label)=bands[i];
            int high=i+1<bands.Length?bands[i+1].low-1:int.MaxValue;
            Require(TownSimulation.Classification(low)==label&&TownSimulation.Classification(high)==label,
                $"Incorrect population band for {label}.");
        }
        StarterRoad();
        Pressure(false);
        Pressure(true);
        RetryFrontage();
        CompetingRequests();
        Review();
        ManualExpansion();
        Debug.Log("System 03 passed. Infill, autonomous and claimed expansion, flood recovery, edited approvals, county totals, farms, saves and multiplayer.");
    }

    static readonly MapPoint Center=new(Math.Round(TerrainMap.ShoreX(TerrainMap.Extent*.5))+17000,TerrainMap.Extent*.5+9500);
    static MapPoint At(double x,double z)=>new(Center.X+x,Center.Z+z);

    static TerrainMap Flat(bool manual=false)
    {
        var map=new TerrainMap(manualRoadsOnly:manual);
        map.BeginStroke();
        map.Dab(Center,1050,1,7,BrushMode.Flatten,100);
        map.EndStroke();
        return map;
    }

    static void StarterRoad()
    {
        var map=Flat(true);
        using var session=new TerrainSession(map);
        session.SetRuralEnabled(false);
        Require(session.PlaceTown(Center)&&map.Roads.Roads.Count==1,
            "Place city did not create its own starter street on an empty map.");
        var town=map.Towns.Towns[1];
        int tick=0;
        void Next()=>map.Towns.Advance(++tick*5.1,_=>false);
        var before=town.Limits;
        while(tick<30&&town.Roads.Count==1)Next();
        Require(town.Roads.Count>1&&town.Homes.Count>3,"The new city never extended its starter street.");
        while(tick<180&&town.Limits.SquareMiles==before.SquareMiles)Next();
        Require(town.Limits.SquareMiles>before.SquareMiles,
            "A city without a county through road could not plan access to its first expansion.");
        int revision=town.MunicipalRevision;
        bool Reached()=>town.Homes.Any(h=>!before.Contains(h.Point));
        for(int i=0;i<40&&!Reached();i++)Next();
        Require(Reached()&&town.MunicipalRevision==revision&&town.Roads.Any(id=>
            map.Roads.Roads[id].Stations.Any(station=>!before.Contains(station.Point))),
            "The first expansion needed another annexation before it could serve new homes.");
    }

    // Import a small pre-annexation map through the public classic save loader.
    // The through street serves two towns and a working farm in the next county.
    [Serializable] sealed class Fixture
    {
        public int version=6,generator=TerrainMap.GeneratorVersion;
        public TerrainMap.SavedSample[] samples;
        public RoadRecord[] roads;
        public FarmRecord[] farms;
        public JurisdictionMap.Definition jurisdictions;
    }

    internal static TerrainMap Create(bool compact=false)
    {
        var map=Flat();
        using var session=new TerrainSession(map);
        Require(session.BuildRoad(RoadRequest.Between(At(-700,0),At(760,0),null,type:RoadType.LocalStreet)),
            "Could not build the test street.");
        Vertex Point(double x,double z)=>new(){x=Center.X+x,z=Center.Z+z};
        JurisdictionMap.Border Box(int x,int z,int right,int top)=>new(){
            points=new[]{Point(x,z),Point(right,z),Point(right,top),Point(x,top),Point(x,z)}};
        var definition=new JurisdictionMap.Definition{
            mapId="millhaven",
            borders=new[]{Box(-3000,-3000,215,3000),Box(215,-3000,3000,3000),
                compact?Box(-95,-65,95,65):Box(-200,-200,200,200),Box(-620,-200,-250,200)},
            areas=new JurisdictionMap.AreaDefinition[]{
                new(){id="west",name="West County",label=Point(-1200,0),ring=new[]{1}},
                new(){id="east",name="East County",label=Point(1200,0),ring=new[]{2}},
                new(){id="millhaven",name="Millhaven",label=Point(0,0),ring=new[]{3},city=true,countyId="west",countySeat=true},
                new(){id="ashland",name="Ashland",label=Point(-435,0),ring=new[]{4},city=true,countyId="west"}
            }};
        var field=new FarmParcel{id=1,land=FarmLand.Wheat,rings=new[]{new FarmRing{points=new FarmVertex[]{
            new(At(235,56)),new(At(375,56)),new(At(375,196)),new(At(235,196))}}}};
        var farm=new FarmRecord{id=1,x=Center.X+310,z=Center.Z+35,accessRoad=1,nextParcel=2,parcels=new[]{field}};
        var file=new Fixture{jurisdictions=definition,samples=map.Export(),
            roads=new[]{map.Roads.Roads[1].Road},farms=new[]{farm}};
        return Restore(path=>File.WriteAllText(path,JsonUtility.ToJson(file)));
    }

    static TerrainMap Restore(Action<string> save)
    {
        string path=Path.Combine(Path.GetTempPath(),"County-municipal-"+Guid.NewGuid().ToString("N")+".json");
        var copy=new TerrainMap();
        try{save(path);copy.Load(path);}
        finally{if(File.Exists(path))File.Delete(path);}
        return copy;
    }

    static void Act(TerrainSession session,Town town,MunicipalAction action,int mask=0)
    {
        Require(session.ManageCity(town.Id,action,town.MunicipalRevision,mask),$"City action failed for {action}.");
    }

    static void Pressure(bool claim)
    {
        var map=Create(compact:true);
        using var session=new TerrainSession(map);
        Require(session.PlaceTown(Center),"Could not found the compact town.");
        var town=map.Towns.Towns[1];
        if(claim)Act(session,town,MunicipalAction.Claim);
        var original=town.Limits;
        double size=original.SquareMiles;
        int homes=town.Homes.Count;
        int tick=0;
        void Next()=>map.Towns.Advance(++tick*5.1,_=>false);
        for(int i=0;i<3;i++)Next();
        Require(town.Homes.Count>homes&&town.Limits.SquareMiles==size&&town.Proposal==null,
            "The town skipped available infill or expanded prematurely.");
        while(tick<200&&town.Limits.SquareMiles==size&&town.Proposal==null)Next();
        Require(town.HouseholdCount>town.Homes.Count,"The constrained town skipped redevelopment.");
        if(!claim)
        {
            Require(town.Limits.SquareMiles>size&&town.Proposal==null,"An autonomous town could not expand under pressure.");
            Require((town.Limits.SquareMiles-size)*640<6,
                "A single need for frontage absorbed more than one side of the compact town.");
            int count=town.Homes.Count;
            bool UsesNewLand()=>town.Homes.Skip(count).Any(home=>home.parcel.boundary[0].points.Any(vertex=>
                !original.Contains(vertex.Point)));
            for(int i=0;i<16&&!UsesNewLand();i++)Next();
            Require(UsesNewLand(),
                "The autonomous expansion did not open new frontage for development.");
            Debug.Log($"System 03 autonomous city expanded from {size*640:F1} to {town.Limits.SquareMiles*640:F1} acres and built on new land.");
            return;
        }
        Require(town.Proposal is {Length:>0},"A claimed town did not ask before expanding.");
        for(int i=0;i<5;i++)Next();
        Require(town.Limits.SquareMiles==size,"A claimed town expanded without approval.");
        Act(session,town,MunicipalAction.Restrict);
        for(int i=0;i<10;i++)Next();
        Require(town.Restricted&&town.Proposal==null&&town.Limits.SquareMiles==size,"Restricted requests continued.");
        Act(session,town,MunicipalAction.Allow);
        Act(session,town,MunicipalAction.Release);
        for(int i=0;i<25&&town.Limits.SquareMiles==size;i++)Next();
        Require(!town.Claimed&&town.Limits.SquareMiles>size,"Releasing the city did not restore autonomy.");
    }

    // An approved eastern parcel floods before the first new house. The city
    // must wait through flooding, then use the western approach without needing
    // a new building in the failed expansion to unlock a second request.
    static void RetryFrontage()
    {
        var map=Create(compact:true);
        using var session=new TerrainSession(map);
        Require(session.PlaceTown(Center),"Could not found the recovery town.");
        var town=map.Towns.Towns[1];
        Act(session,town,MunicipalAction.Claim);
        Act(session,town,MunicipalAction.Request);
        int east=Array.FindIndex(town.Proposal,p=>p.name.StartsWith("East",StringComparison.Ordinal));
        Require(east>=0,"No eastern parcel for the flood test.");
        Act(session,town,MunicipalAction.Approve,1<<east);
        Act(session,town,MunicipalAction.Release);
        var before=town.Limits;
        int homes=town.Homes.Count;
        double time=0;
        bool Existing(MapPoint p)=>town.Homes.Any(h=>Math.Abs(h.x-p.X)<.01&&Math.Abs(h.z-p.Z)<.01);
        for(int i=0;i<16;i++)map.Towns.Advance(time+=5.1,p=>!Existing(p));
        // Binding the nearby farm's activity field can replace Area with a
        // copy of the same survey even while the legal boundary is unchanged.
        Require(town.Limits.SquareMiles==before.SquareMiles&&town.Homes.Count==homes,
            $"A flood changed the town from {before.SquareMiles*640:F1} to {town.Limits.SquareMiles*640:F1} acres, "+
            $"or from {homes} to {town.Homes.Count} homes.");
        for(int i=0;i<30&&town.Homes.Count==homes;i++)
            map.Towns.Advance(time+=5.1,p=>p.X>=Center.X-95&&!Existing(p));
        Require(town.Limits.SquareMiles>before.SquareMiles&&town.Homes.Count>homes&&town.Homes[^1].x<Center.X-95,
            "An unbuilt annexation permanently blocked the usable approach on the other side.");
    }

    static void CompetingRequests()
    {
        var map=Create();
        using var session=new TerrainSession(map);
        Require(session.PlaceTown(Center)&&session.PlaceTown(At(-435,0)),"Could not found both neighboring towns.");
        var first=map.Towns.Towns[1];
        var second=map.Towns.Towns[2];
        foreach(var city in new[]{first,second})
        {
            Act(session,city,MunicipalAction.Claim);
            Act(session,city,MunicipalAction.Request);
        }
        // The 50 m strip along the street lies between the two city limits.
        // A review can become stale while its owner is choosing parcels.
        for(int i=0;i<first.Proposal.Length;i++)
        for(int j=0;j<second.Proposal.Length;j++)
        {
            var shared=Clipper.Intersect(Shape(first.Proposal[i]),Shape(second.Proposal[j]),FillRule.NonZero);
            if(shared.Count==0)continue;
            int revision=second.MunicipalRevision;
            double area=second.Limits.SquareMiles;
            Act(session,first,MunicipalAction.Approve,1<<i);
            Require(!session.ManageCity(second.Id,MunicipalAction.Approve,revision,1<<j)&&
                second.Limits.SquareMiles==area&&
                Clipper.Intersect(Shape(first.Limits),Shape(second.Limits),FillRule.NonZero).Count==0,
                "Both municipalities absorbed the same street frontage.");
            return;
        }
        Require(false,"Fixture lacks competing requests on the shared road.");
    }

    static void Review()
    {
        var original=Create();
        using(var session=new TerrainSession(original))
        {
            Require(session.PlaceTown(Center),"Could not found Millhaven.");
            var city=original.Towns.Towns[1];
            double size=city.Limits.SquareMiles;
            Act(session,city,MunicipalAction.Claim);
            Act(session,city,MunicipalAction.Request);
            Act(session,city,MunicipalAction.Defer);
            Require(city.Deferred&&city.Limits.SquareMiles==size,"Deferral changed the city.");
        }
        var map=Restore(path=>original.Save(path));
        using var host=new TerrainSession(map);
        var town=map.Towns.Towns[1];
        var before=town.Limits;
        Require(town.Claimed&&town.Deferred&&town.Proposal is {Length:>1},"Reload lost the deferred request.");
        int stale=town.MunicipalRevision;
        Act(host,town,MunicipalAction.Reject);
        Require(!town.Deferred&&town.Proposal==null&&town.Limits.SquareMiles==before.SquareMiles,
            "Rejecting a deferred request changed the bounds or left it open.");
        Act(host,town,MunicipalAction.Request);
        var parcels=town.Proposal;
        Require(parcels is {Length:>1}&&parcels.Sum(parcel=>parcel.homes)>0&&town.RemainingCapacity>=0,
            "The review lacks selectable proposals or housing estimates.");
        var farm=map.Farms.Farms[1];
        var farmer=Grid(farm.Home);
        var neighbor=Shape(map.Jurisdictions.Find("ashland"));
        int selected=0;
        for(int i=0;i<parcels.Length;i++)
        {
            var parcel=parcels[i];
            var land=Shape(parcel);
            Require(parcel.Acres>0&&Clipper.Intersect(land,neighbor,FillRule.NonZero).Count==0,
                "The proposal could swallow a neighboring municipality.");
            if(Clipper.PointInPolygon(farmer,land[0])==PointInPolygonResult.IsInside)
            {
                Require(parcel.farms==1&&parcel.properties>=1,"The affected farm is absent from the review.");
                selected=1<<i;
            }
        }
        Require(selected>0,"The adjacent farm was omitted from the available proposals.");
        Require(!host.ManageCity(town.Id,MunicipalAction.Approve,stale,selected)&&
            !host.ManageCity(town.Id,MunicipalAction.Approve,town.MunicipalRevision)&&
            before.SquareMiles==town.Limits.SquareMiles,"A stale or empty approval was accepted.");

        // Approving every parcel may surround a neighbor, but must not take any of its land.
        var full=Restore(path=>map.Save(path));
        using(var session=new TerrainSession(full))
        {
            var city=full.Towns.Towns[1];
            Act(session,city,MunicipalAction.Approve,(1<<parcels.Length)-1);
            Require(Clipper.Intersect(Shape(city.Limits),neighbor,FillRule.NonZero).Count==0&&
                Math.Abs((city.Limits.SquareMiles-before.SquareMiles)*640-parcels.Sum(p=>p.Acres))<.01,
                "Full approval included an adjoining city or changed the surveyed acreage.");
        }

        // Join during review, then check both the live decision and the saved result.
        var remote=new TerrainMap();
        using var guest=new TerrainSession(remote);
        host.SetSimulationSpeed(0);
        host.Host(0);
        guest.Join("127.0.0.1",host.Port);
        Wait(()=>guest.Ready);
        var replica=remote.Towns.Towns[1];
        Require(replica.Claimed&&replica.Proposal?.Length==parcels.Length&&!guest.CanManageCity(replica)&&
            !guest.ManageCity(replica.Id,MunicipalAction.Approve,replica.MunicipalRevision,selected),
            "A late guest lost the proposal or could approve another player's claim.");
        int residents=town.Residents;
        Require(residents==town.HouseholdCount*3&&map.Towns.CountyResidents("east")==3&&
            map.Towns.CountyResidents("west")==residents,"The unincorporated farm was counted in the wrong jurisdiction.");
        string field=JsonUtility.ToJson(farm.Fields[0].Record);
        Act(host,town,MunicipalAction.Approve,selected);
        Wait(()=>remote.Towns.Towns[1].MunicipalRevision==town.MunicipalRevision);
        VerifyFarm(map);
        VerifyFarm(remote);
        VerifyFarm(Restore(path=>map.Save(path)));
        Debug.Log($"System 03 approved 1 of {parcels.Length} parcels, adding {(town.Limits.SquareMiles-before.SquareMiles)*640:F1} acres. "+
            $"Millhaven now has {town.Residents} residents across two counties. Verified on host, guest and reload.");

        void Wait(Func<bool> done)
        {
            var watch=System.Diagnostics.Stopwatch.StartNew();
            while(!done()&&watch.ElapsedMilliseconds<8000){host.Pump();guest.Pump();Thread.Sleep(8);}
            Require(done(),"Municipal update did not synchronize. "+host.Status+" / "+guest.Status);
        }
        void VerifyFarm(TerrainMap state)
        {
            var city=state.Towns.Towns[1];
            var mapAreas=state.Jurisdictions;
            Require(city.Claimed&&city.Proposal==null&&city.Name==before.Name&&city.Limits.Id==before.Id&&
                mapAreas.SeatOf(mapAreas.Find("west"))?.Id==before.Id&&mapAreas.CityAt(farm.Home)?.Id==before.Id&&
                mapAreas.CityAt(At(-435,0))?.Id=="ashland","The approved city lost its seat, identity, or neighbor.");
            var added=Clipper.Difference(Shape(city.Limits),Shape(before),FillRule.NonZero);
            for(int i=0;i<parcels.Length;i++)
            {
                var land=Shape(parcels[i]);
                if((selected&(1<<i))!=0)
                    Require(Clipper.Difference(land,added,FillRule.NonZero).Count==0&&
                        Clipper.Difference(added,land,FillRule.NonZero).Count==0,
                        "The boundary differs from the selected parcel.");
                else Require(Clipper.Intersect(land,added,FillRule.NonZero).Count==0,"A declined property was added.");
            }
            var owner=state.Farms.At(farm.Home);
            Require(owner?.Id==farm.Id&&owner.AccessRoad==farm.AccessRoad&&state.Roads.Roads.ContainsKey(owner.AccessRoad)&&
                owner.WheatCount==1&&JsonUtility.ToJson(owner.Fields[0].Record)==field&&
                state.Farms.At(farm.Fields[0].Center)==owner,"Annexation changed farm ownership, crops, acreage or road access.");
            Require(mapAreas.CountyAt(At(214,0))?.Id=="west"&&mapAreas.CountyAt(At(216,0))?.Id=="east"&&
                mapAreas.RelatedAreas(city.Limits).Count==2&&city.Residents==residents+3&&
                state.Towns.CountyResidents("west")==residents&&state.Towns.CountyResidents("east")==3&&
                city.ResidentsByCounty["west"]==residents&&city.ResidentsByCounty["east"]==3&&
                city.ResidentsByCounty.Values.Sum()==city.Residents&&city.Stage==TownSimulation.Classification(city.Residents),
                "County line moved or the annexed household was counted incorrectly.");
        }
    }

    static void ManualExpansion()
    {
        var map=Create();
        using var host=new TerrainSession(map);
        Require(host.PlaceTown(Center),"Could not establish the manual expansion fixture.");
        host.SetSimulationSpeed(0);
        var town=map.Towns.Towns[1];
        var original=town.Limits;
        int revision=town.MunicipalRevision;
        FarmVertex[] Sketch(params (int x,int z)[] points)=>
            points.Select(p=>new FarmVertex(At(p.x,p.z))).ToArray();
        void Reject(FarmVertex[] points,string description)
        {
            Require(!host.ExpandCity(town.Id,revision,points)&&town.MunicipalRevision==revision&&
                town.Limits.SquareMiles==original.SquareMiles&&!town.Claimed,
                "Invalid manual expansion changed the city. "+description);
        }
        Reject(Sketch((0,180),(120,340)),"Too few corners.");
        Reject(Enumerable.Range(0,65).Select(i=>new FarmVertex(At(115*Math.Cos(i*2*Math.PI/65),
            230+115*Math.Sin(i*2*Math.PI/65)))).ToArray(),"Too many corners.");
        Reject(Sketch((0,0),(80,20),(60,60)),"No new land.");
        Reject(Sketch((-50,235),(60,235),(0,400)),"Detached land.");
        Reject(Sketch((-180,-60),(-350,-60),(-350,60),(-180,60)),"Crossed Ashland.");
        Reject(Sketch((-140,180),(150,330),(-140,330),(150,180)),"Self-crossing outline.");
        // The two arms touch the northern limit but enclose an unincorporated island.
        Reject(Sketch((-140,180),(-80,180),(-80,300),(80,300),(80,180),(140,180),
            (140,360),(-140,360)),"A hole in the merged city.");

        // A clockwise triangle touches a roadless part of the boundary.
        var north=Sketch((-120,200),(0,360),(120,200));
        int homes=town.Homes.Count,roads=map.Roads.Roads.Count;
        Require(host.ExpandCity(town.Id,revision,north)&&!town.Claimed&&town.MunicipalRevision==revision+1&&
            map.Jurisdictions.CityAt(At(0,300))?.Id==original.Id&&town.Homes.Count==homes&&
            map.Roads.Roads.Count==roads&&Math.Abs(Clipper.Area(Shape(town.Limits))-
                Clipper.Area(Shape(original))-19200*10000)<1,
            "A shared-edge sketch changed autonomy, streets, homes or the selected area.");
        var east=Sketch((145,-50),(400,-50),(400,198),(145,198));
        Require(!host.ExpandCity(town.Id,revision,east),"A stale sketch expanded the city.");
        Act(host,town,MunicipalAction.Claim);
        Act(host,town,MunicipalAction.Request);
        Act(host,town,MunicipalAction.Defer);
        revision=town.MunicipalRevision;
        Require(!host.ExpandCity(town.Id,revision,north)&&town.Deferred&&town.Proposal!=null&&
            town.MunicipalRevision==revision,"An invalid sketch discarded the existing request.");
        Require(host.ExpandCity(town.Id,revision,east)&&town.Claimed&&!town.Deferred&&town.Proposal==null&&
            town.Limits.Contains(map.Farms.Farms[1].Home)&&map.Farms.Farms[1].WheatCount==1,
            "An overlapping sketch lost the claim, kept a stale proposal or disturbed the farm.");
        Act(host,town,MunicipalAction.Restrict);
        var remote=new TerrainMap();
        using var guest=new TerrainSession(remote);
        host.Host(0);
        guest.Join("127.0.0.1",host.Port);
        Wait(()=>guest.Ready);
        var replica=remote.Towns.Towns[1];
        var south=Sketch((-100,-350),(100,-350),(100,-150),(-100,-150));
        Require(!guest.ExpandCity(replica.Id,replica.MunicipalRevision,south)&&
            host.ExpandCity(town.Id,town.MunicipalRevision,south)&&town.Claimed&&town.Restricted,
            "Manual expansion ignored ownership or changed the owner's restriction.");
        Wait(()=>replica.MunicipalRevision==town.MunicipalRevision);
        Act(host,town,MunicipalAction.Release);
        Wait(()=>!replica.Claimed);
        Act(guest,replica,MunicipalAction.Claim);
        Wait(()=>town.Claimed&&guest.CanManageCity(replica)&&town.MunicipalRevision==replica.MunicipalRevision);
        var tip=Sketch((-50,-350),(0,-460),(50,-350));
        Require(guest.ExpandCity(replica.Id,replica.MunicipalRevision,tip),"Guest owner could not submit a sketch.");
        Wait(()=>town.Limits.Contains(At(0,-400))&&replica.MunicipalRevision==town.MunicipalRevision);
        foreach(var state in new[]{remote,Restore(path=>map.Save(path))})
        {
            var city=state.Towns.Towns[1];
            Require(city.Claimed&&!city.Restricted&&city.MunicipalRevision==town.MunicipalRevision&&
                Clipper.Xor(Shape(city.Limits),Shape(town.Limits),FillRule.NonZero).Count==0&&
                state.Jurisdictions.CityAt(At(0,-400))?.Id==original.Id,
                "The manual expansion diverged on the guest or after reloading.");
        }
        Debug.Log("Manual city expansion passed geometry, pending requests, ownership, multiplayer and reload checks.");

        void Wait(Func<bool> done)
        {
            var watch=System.Diagnostics.Stopwatch.StartNew();
            while(!done()&&watch.ElapsedMilliseconds<8000){host.Pump();guest.Pump();Thread.Sleep(8);}
            Require(done(),"Manual expansion did not synchronize. "+host.Status+" / "+guest.Status);
        }
    }

    static Point64 Grid(MapPoint p)=>new(Math.Round(p.X*100),Math.Round(p.Z*100));
    static Paths64 Shape(Area area)=>new(){new Path64(area.Perimeter.Select(Grid))};
    static Paths64 Shape(AnnexParcel parcel)=>new(){new Path64(parcel.points.Select(p=>Grid(p.Point)))};
    static void Require(bool ok,string message){if(!ok)throw new InvalidOperationException("Municipal growth: "+message);}
}
