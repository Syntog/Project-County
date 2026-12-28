#if COUNTY_BRIDGE_TESTS
using ProjectCounty.Foundation;
using Json=UnityEngine.JsonUtility;

internal static class OwnershipChecks
{
    static void Check(bool ok,string reason)
    {
        if(!ok)throw new InvalidOperationException("Land ownership | "+reason);
    }

    public static void Run(DirectoryInfo root,Func<Order,Snapshot> send)
    {
        // A camera visit should produce no edits or server-side IDs. Compare
        // a frequently viewed area with one first queried centuries later.
        var a=new TerrainMap().Towns;
        var b=new TerrainMap().Towns;
        var remote=new FarmBounds(1115000,840000,1131000,856000);
        var elsewhere=new FarmBounds(1060000,930000,1067000,937000);
        var original=a.VisibleHoldings(remote).ToArray();
        double claimed=original.Count(h=>h.Claimed(0))/(double)original.Length;
        Check(original.Length>50&&claimed is >.10 and <.30,$"Initial claims {claimed:P1} from {original.Length} titles.");
        Check(a.ExportOwnership()==null,"Looking at a remote tile changed the game.");
        a.AdvanceTenure(1650);
        _=a.VisibleHoldings(remote).ToArray();
        a.AdvanceTenure(1450);
        b.AdvanceTenure(3100);
        _=b.VisibleHoldings(elsewhere).ToArray();
        var settled=a.VisibleHoldings(remote).ToArray();
        Check(settled.All(h=>h.Claimed(3100))&&settled.Any(h=>h.Generation>0)&&settled.Length>original.Length,
            "Rural claims or inheritance did not progress.");
        static (int,int,int,int,int,double) Identity(TownSimulation.Holding h)=>
            (h.Id,h.Holder,h.Generation,h.Since,h.Inherited,h.Acres);
        Check(settled.Select(Identity).SequenceEqual(b.VisibleHoldings(remote).Select(Identity)),
            "Opening order or update cadence changed ownership.");
        Check(a.ExportOwnership().titles.Length==0,"Previewing titles persisted a camera cache.");

        var start=send(new(){action="new",kind="starter",span=2600});
        var home=start.shapes.First(s=>s.type=="house");
        var inspect=send(new(){action="inspect",layers="ownership",x=home.x,y=home.y});
        Check(inspect.detail.Contains("title")&&inspect.analysis.Any(pixel=>(uint)pixel>>24 is >0 and <255)&&
            inspect.seconds==start.seconds&&inspect.population==start.population,"Missing developed title or overlay.");
        var far=send(new(){action="view",layers="ownership",cx=remote.Center.X,cy=remote.Center.Z,span=11000});
        Check(far.analysis.Any(pixel=>(uint)pixel>>24==54)&&far.analysis.Any(pixel=>(uint)pixel>>24==164),
            "A distant view must include owned and unclaimed holdings.");
        const string name="Regional titles";
        send(new(){action="save",name=name,layers="ownership",cx=start.cx,cy=start.cy,span=start.span});
        var archive=new GameSaves(root.FullName);
        var file=archive.Read(archive.List().Single(e=>e.Name==name&&!e.Backup));
        Check(file.ownership?.titles.Any(h=>h.remaining!=null)==true,"No acquisition or right of way saved.");
        var restored=new TerrainMap();
        restored.LoadSave(file);
        var current=restored.Towns.ExportOwnership();
        Check(Json.ToJson(current)==Json.ToJson(file.ownership),"Available land, permits or successions changed on restore.");
        var loaded=send(new(){action="load",name=name});
        Check(loaded.layers.Split(',').Contains("ownership")&&loaded.analysis.Any(pixel=>pixel!=0),
            "Ownership overlay did not survive reload.");
        var duplicate=Json.FromJson<OwnershipRecord>(Json.ToJson(current));
        duplicate.titles[1].Id=duplicate.titles[0].Id;
        Check(!TownSimulation.ValidOwnership(duplicate,restored.ExtentMetres),"Accepted a duplicate title.");
        var guest=new TerrainMap().Towns;
        void Sync(bool all)
        {
            foreach(var batch in restored.Towns.TitleUpdates(all))
            {
                Check(batch.titles.Length<=TownSimulation.TitleBatchSize,"Exceeded title packet count.");
                guest.ReceiveTitles(Json.FromJson<OwnershipRecord>(Json.ToJson(batch)));
            }
            restored.Towns.ClearTitleUpdates();
            var hostTitles=restored.Towns.ExportOwnership();
            var remoteTitles=guest.ExportOwnership();
            Check(hostTitles.turn==remoteTitles.turn&&Json.ToJson(hostTitles.titles)==Json.ToJson(remoteTitles.titles),
                "Host and guest disagree on current titles.");
        }
        Sync(true);
        restored.Towns.AdvanceTenure(800);
        Check(restored.Towns.OwnershipChanged,"A generation passed without a transfer.");
        Sync(false);

        // Isolate incorporation from terrain retries. Supply an approved
        // neighborhood crossing the old line with a council restriction set.
        var town=restored.Towns.Towns.Values.First();
        var originalLimits=town.Limits;
        restored.Towns.ActivatePlanner(town);
        town.policy.owner="host";
        town.policy.restricted=true;
        double x=originalLimits.maxX,z=town.Center.Z;
        var approved=new TownSimulation.Tract(new(0,0),
            [new(x-100,z-160),new(x+470,z-160),new(x+470,z+160),new(x-100,z+160)],1,1);
        restored.Towns.tracts.Add(approved);
        restored.Towns.FollowNetwork(town);
        Check(town.Limits.SquareMiles>originalLimits.SquareMiles&&town.policy.outline!=null&&
            approved.Corners.All(p=>town.Limits.Contains(p))&&town.Proposal==null&&
            restored.Jurisdictions.CityAt(approved.District.focus.Point)?.Id==town.Limits.Id,
            "An approved neighborhood was left outside the municipal perimeter.");
        int revision=town.MunicipalRevision;
        restored.Towns.FollowNetwork(town);
        Check(town.MunicipalRevision==revision,"An unchanged street network annexed land twice.");
        Console.WriteLine($"Ownership passed with {claimed:P1} initial claims, {original.Length} to {settled.Length} remote titles and {current.titles.Length} saved titles.");
    }
}
#endif
