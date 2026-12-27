#if COUNTY_BRIDGE_TESTS
using System.Text.Json;
using ProjectCounty.Foundation;

// Exercise the same query, overlay and camera contracts used by the Signal HUD.
internal sealed class SignalChecks(Func<Order,bool,Snapshot> send)
{
    static void Check(bool ok,string message)
    {
        if(!ok)throw new InvalidDataException("Signal | "+message);
    }

    Snapshot Request(Order o)=>send(o,true);

    JsonElement Page(string route,int page=0,string query="")
    {
        var result=Request(new(){action="directory",kind=route,value=page,name=query});
        using var doc=JsonDocument.Parse(result.detail);
        var data=doc.RootElement;
        Check(result.grid==3&&data.GetProperty("rows").GetArrayLength()<=7,"directory payload "+route);
        return data.Clone();
    }

    static string Text(JsonElement node,string property)=>node.GetProperty(property).GetString();
    static JsonElement First(JsonElement page)=>page.GetProperty("rows")[0];

    static void Unchanged(Snapshot before,Snapshot after)
    {
        Check(before.seed==after.seed&&before.span==after.span&&before.cx==after.cx&&before.cy==after.cy&&
            before.pitch==after.pitch&&before.yaw==after.yaw&&before.seconds==after.seconds&&
            before.roads==after.roads&&before.farms==after.farms&&before.population==after.population&&
            before.heights.SequenceEqual(after.heights),"a read-only query changed the active county or camera");
    }

    public void DirectoryAndLayers(Snapshot expanded)
    {
        var nation=Page("government");
        var hover=Request(new(){action="phasehover",x=expanded.cx,y=expanded.cy});
        Check(hover.grid==3 && hover.detail.Length>0,"city phase pointer query");
        var last=Page("government",999);
        Check(Text(nation,"group")=="Counties"&&nation.GetProperty("rows").GetArrayLength()==7&&
            last.GetProperty("page").GetInt32()==nation.GetProperty("pages").GetInt32()-1&&
            Text(First(nation),"key")!=Text(First(last),"key"),"county pagination or page clamping");
        var county=First(nation);
        string key=Text(county,"key");
        var search=Page("government",query:Text(county,"name").ToLowerInvariant());
        Check(Text(First(search),"key")==key&&Text(Page(key),"layer")=="county","county search or detail");
        var city=Page(Text(First(Page("cities")),"key"));
        Check(city.GetProperty("developed").GetBoolean()&&Text(city,"layer")=="city","developed city detail");
        var farm=Page(Text(First(Page("farms")),"key"));
        var field=Page(Text(First(farm),"key"));
        Check(Text(field,"layer")=="parcels"&&Text(First(field),"note")=="Selected field","farm to field drill-down");
        send(new(){action="directory",kind="area/nonexistent"},false);
        Unchanged(expanded,Request(new(){action="view"}));

        // Deliberately vary click order. Each mask must preserve its own last
        // selected legend when the save restores the canonical switch order.
        const string switches="roadnet,structures,streets,parcels,counties,states,cities,phases,contours,fertility,depth,shoreline";
        const string chosen=switches+",history,access,blocks,widening,pressure,neighborhoods";
        const string restored=switches+",access,history,blocks,pressure,widening,neighborhoods";
        var natural=Request(new(){action="view",partition=true});
        var pixels=(int[])natural.colors.Clone();
        var stacked=Request(new(){action="view",layers=chosen,partition=true});
        Check(!stacked.naturalView&&stacked.grid==natural.grid&&stacked.heights.SequenceEqual(natural.heights)&&
            !stacked.colors.SequenceEqual(pixels)&&natural.colors.SequenceEqual(pixels),"overlay mutated native terrain or cached colors");
        var saved=Request(new(){action="save",name="Signal layers",layers=chosen});
        var off=Request(new(){action="view",partition=true});
        Check(off.naturalView&&off.colors.SequenceEqual(pixels),"clearing overlays did not restore the base terrain");
        var loaded=Request(new(){action="load",name="Signal layers"});
        Check(loaded.layers==restored&&!loaded.naturalView&&loaded.colors.SequenceEqual(saved.colors),
            "stacked overlay save, colors or selected legends changed: "+loaded.layers);
        var reopened=Request(new(){action="view",partition=true,layers=loaded.layers});
        Check(reopened.grid==stacked.grid&&reopened.heights.SequenceEqual(stacked.heights)&&
            reopened.colors.SequenceEqual(stacked.colors),"reloaded overlay changed the streamed window");
        var plain=Request(new(){action="load",name="Expanded"});
        Check(plain.layers==""&&plain.naturalView,"layers leaked into another save");
        Console.WriteLine("Directory pagination, lookup, city and field links, stacked overlays and save legends passed.");
    }

    public Snapshot LaunchPreview()
    {
        var before=Request(new(){action="view"});
        Snapshot Preview(string kind,string code,double zoom=1,double x=.5,double y=.5)
        {
            var frame=Request(new(){action="worldpreview",kind=kind,name="survey-12",seed=code,value=zoom,cx=x,cy=y});
            Check(frame.name=="survey-12"&&frame.grid==512&&frame.span==frame.extent/zoom&&
                frame.colors.Any(c=>(c>>24&1)!=0)&&frame.towns>0&&frame.farms>0,
                "preview token, raster, survey or county boundaries missing for "+kind);
            return frame;
        }
        foreach(var kind in new[]{"starter","classic"})
            Check(Preview(kind,"").seed==kind,"fixed-world preview key");
        send(new(){action="worldpreview",kind="CO",seed="not-a-world-code"},false);
        const string code="PCW21-CO-360183-50-50-50-50";
        var atlas=Preview("CO","360183");
        var facts=atlas.shapes.Single(s=>s.type=="survey");
        Check(atlas.seed==code&&atlas.extent==402336&&atlas.jobs>0&&atlas.colors.Any(c=>(c>>24&2)!=0)&&facts.x>0&&
            facts.y>0&&facts.x+facts.y<=1.000001&&facts.x2 is >=0 and <=100&&
            Math.Abs(facts.y2-facts.x*62500)<.01,"invalid land survey");
        var seat=atlas.shapes.First(s=>s.color==2&&s.x>3000&&s.y>3000&&
            s.x<atlas.extent-3000&&s.y<atlas.extent-3000);
        var detail=Preview("CO",code,4,seat.x/atlas.extent,seat.y/atlas.extent);
        Check(detail.cameraX<=seat.x&&detail.cameraY<=seat.y&&seat.x<=detail.cameraX+detail.span&&
            seat.y<=detail.cameraY+detail.span&&!detail.heights.SequenceEqual(atlas.heights),
            "zoomed survey does not cover the selected seat");
        Unchanged(before,Request(new(){action="view"}));
        var created=Request(new(){action="new",kind="CO",seed=code,x=seat.x,y=seat.y,value=1,span=5600});
        Check(created.seed==atlas.seed&&created.extent==atlas.extent&&created.cx==seat.x&&created.cy==seat.y,
            "selected seat lost during world creation");
        var state=Page(Text(First(Page("government")),"key"));
        Check(Text(state,"layer")=="state"&&Text(Page(Text(First(state),"key")),"layer")=="county",
            "generated state to county navigation");
        string seatName=seat.type.Split('\t')[0];
        var seats=Page("seats",query:seatName);
        Check(seats.GetProperty("rows").EnumerateArray().Any(r=>Text(r,"value")==seatName&&Text(r,"other").StartsWith("area/")),
            "preview seat missing from the playable directory");
        Console.WriteLine("Fixed and generated previews, zoom, selected start, state directory and county seat lookup passed.");
        return created;
    }
}
#endif
