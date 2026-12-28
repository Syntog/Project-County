using System;
using System.Collections.Generic;
using ProjectCounty.Foundation;

namespace RoadLab;

// Road Lab defaults, shared immutably by the world preview and the simulation.
internal static class Tuning
{
    const string Local = "Local streets", Collector = "Collectors", Main = "Arterials";
    const string Growth = "Growth", Route = "Route scoring", Ground = "Terrain", Flow = "Through roads";
    public const string Estates = "Neighborhoods";

    public static IReadOnlyList<Knob> All { get; } = new Knob[]
    {
        new("roadsFirst", Estates, "Roads first", "Reserve a whole neighborhood, build every approved road, then release its blocks for housing. Switch off to compare with incremental growth.", "", 0, 1, 1, 1),
        new("flowPlans", Estates, "Flowing neighborhoods", "Carry collectors and arterials through irregular neighborhoods. Switch off to replay the previous four-sided plans.", "", 0, 1, 1, 1),
        new("blockFit", "Infill", "Plan blocks for homes","Test lot rows before committing streets, then recover vacant frontage and share narrow remnants.","",0,1,1,1),
        new("fillGoal","Infill","Utilization target","Higher asks the survey to look for more usable land before accepting a layout.","%",50,100,5,90),
        new("infillRoads","Infill","Interior streets","Maximum extra streets for deep blocks per neighborhood. Zero keeps the original streets.","roads",0,8,1,3),
        new("infillYield","Infill","New lots per street","Higher requires more extra accessible lots to justify a new street.","lots",1,20,1,4),
        new("yardLimit","Infill","Extra yard area","Maximum extra area relative to the lot target when sharing leftover land.","%",0,120,5,55),
        new("rearChance","Infill","Rear homes","Chance to test a rear house with its own driveway through a deep row.","%",0,100,5,65),
        new("ruralMode","Rural","Countryside","Seed a county network and let owners, road crews and rural households compete for land.","",0,1,1,1),
        new("startMode","Rural","Starting landscape","Clean Start begins with basic access and no homes. Established Countryside adds older claims, connected roads and existing homes that count toward demand.","",0,1,1,0),
        new("sizeMix","Rural","Lot sizes","Uniform draws evenly across the range. Mixed favors small homesites. Dynamic also varies by district, distance, terrain and nearby lots.","",0,2,1,2),
        new("ruralShare","Rural","Rural households","Share of job-supported households seeking rural homes. Each household counts once.","%",0,100,1,15),
        new("ruralMin","Rural","Minimum lot","Smallest permitted rural property. Raising this value favors larger holdings.","ac",1,50,1,1),
        new("ruralMax","Rural","Maximum lot","Largest permitted rural property. Lower values reduce the amount of land used per home.","ac",1,50,1,50),
        new("estateShare","Rural","Large properties","Base chance of requesting 10–50 acres in Mixed and Dynamic modes. The lot limits always apply.","%",0,100,1,18),
        new("ruralFront","Rural","Min. frontage","Minimum rural parcel frontage. Wider lots leave fewer entrances per road.","ft",60,500,10,150),
        new("driveMax","Rural","Max. driveway","Upper limit on rural driveway length. Longer drives allow deeper setbacks.","ft",100,2500,50,1500),
        new("countySpacing","Rural","County road spacing","Approximate distance between opportunities to branch the county network.","mi",.5,4,.1,1.5),
        new("countyBend","Rural","Road curvature","Higher allows stronger changes of direction on county roads.","%",0,100,5,35),
        new("ruralCluster","Rural","Rural clustering","Chance to test a side road for a group of homes.","%",0,100,5,40),
        new("sharedLane","Rural","Shared lanes","Chance to serve a cluster with a shared private lane instead of a public rural road.","%",0,100,5,25),
        new("ruralProtect","Rural","Future connections","Chance of keeping a crossing clear where a side road could be extended later.","%",0,100,5,80),
        new("districtAcres","Districts","District size","Target acreage for neighboring rural phases. Boundaries follow the land survey and available connections.","ac",640,5120,160,2080),
        new("districtOverlap","Districts","Start next phase","Share of usable frontage scheduled before extending connected county roads. Lower values start earlier.","%",50,100,5,90),
        new("localMix","Districts","Regional variation","Strength of local differences in the chance of a large property. Distant, quiet districts tend toward larger parcels.","%",0,100,5,70),
        new("similarLots","Districts","Neighbor influence","Chance to favor a similar size to the last property on the same bank in Dynamic mode.","%",0,100,5,25),
        new("sizeFlex","Districts","Acreage tolerance","Allowed departure from the requested size. A poor fit moves the search along the road.","%",0,40,1,10),
        new("assembly","Districts","Owners per purchase","Maximum number of independent owners in one purchase. Every affected owner must agree.","",1,10,1,4),
        new("lotAspect","Districts","Depth to width","Limits how deep a property can extend relative to its main width.","×",2,10,1,6),
        new("flags","Districts","Flag lots","Chance of a narrow private entrance to a wider rear homesite. These have their own frontage minimum.","%",0,60,5,10),
        new("flagFront","Districts","Flag frontage","Minimum width of the road entrance for a flag lot.","ft",20,120,5,30),
        new("laneHomes","Districts","Shared lane limit","Maximum homes served by one shared private lane.","",1,15,1,6),
        new("laneWidth","Districts","Shared lane width","Minimum clear corridor for a private lane including shoulders.","ft",16,50,2,24),
        new("historyYears","Tenure","Previous history","Years of prior ownership to simulate in Established Countryside.","yr",0,200,10,100),
        new("existingShare","Tenure","Existing rural homes","Target share of rural demand already living along the established network at review zero.","%",0,50,1,8),
        new("generation","Tenure","Generation length","Average time between transfers. Each simulated year takes ten reviews.","yr",15,100,5,40),
        new("divideLand","Tenure","Inheritance splits","Chance heirs divide eligible undeveloped land. Otherwise they share, sell or buy out the holding.","%",0,100,5,30),
        new("farmScale","Tenure","Large holdings","Chance of preserving a large tract during each survey split. Remote land stays together more often.","%",0,100,5,35),
        new("trips","Traffic","Daily trips per home","Estimated trips routed down connected roads to the jobs corridor.","",1,15,1,6),
        new("countyCapacity","Traffic","County capacity","Daily trips a gravel county road can handle. Smaller roads scale from this value.","trips",100,5000,50,600),
        new("reviewLoad","Traffic","Consider upgrade","Capacity used before a project enters review. Forecast demand can trigger an early review.","%",50,100,5,90),
        new("forecastLoad","Traffic","Forecast weight","Share of planned trips used to screen roads. Actual trips authorize construction.","%",0,100,5,50),
        new("overloadTime","Traffic","Sustained overload","Reviews at or above capacity before crews act. Severe overload can trigger immediate work.","rev",0,100,5,20),
        new("criticalLoad","Traffic","Critical traffic","Capacity used before a road skips the waiting period.","%",105,200,5,120),
        new("paveLoad","Traffic","Paving threshold","Share of gravel capacity needed for chip seal. Further demand supports asphalt and heavy duty pavement.","%",25,150,5,75),
        new("initialClaims","Ownership","Initial claims","Approximate share of parent parcels already in private hands at review zero.","%",0,100,5,20),
        new("claimYears","Ownership","Full settlement","Review when all parent holdings have a claimant. New land follows the same clock.","rev",100,10000,100,3000),
        new("ownerPressure","Ownership","Development pressure","Scales how much nearby streets, employers and demand encourage sales.","%",0,200,5,100),
        new("ownerKeep","Ownership","Preservationists","Relative frequency of owners who refuse sales and voluntary road access. If all weights are zero, owners are flexible.","wt",0,100,1,15),
        new("ownerTrad","Ownership","Traditional owners","Relative frequency of owners who retain a large part of a holding.","wt",0,100,1,30),
        new("ownerFlex","Ownership","Flexible owners","Relative frequency of owners willing to sell when pressure builds.","wt",0,100,1,30),
        new("ownerInvest","Ownership","Investors","Relative frequency of owners waiting for a higher offer.","wt",0,100,1,15),
        new("ownerDev","Ownership","Developers","Relative frequency of owners who welcome subdivision.","wt",0,100,1,10),
        new("keepAcres","Ownership","Retained homesite","Minimum acreage an owner keeps when selling surplus land around a rural home.","ac",1,20,1,2),
        new("offerDelay","Ownership","Offer cooldown","Wait at least this many reviews and require changed conditions before reopening a refusal.","rev",10,500,10,80),
        new("arterialOnly","Access","Arterial eminent domain","Only arterials may acquire a strip without consent. All other roads require agreement.","",0,1,1,1),
        new("forcedCost","Access","Acquisition penalty","Higher discourages taking an arterial strip even if other conditions allow it.","pts",0,500,5,125),
        new("cutCost","Access","Division penalty","Higher favors routes that avoid splitting a property.","pts",0,400,5,100),
        new("edgeCredit","Access","Boundary bonus","Higher favors following an existing parcel boundary.","pts",0,200,5,40),
        new("dealCredit","Access","Agreement bonus","Higher favors routes with voluntary right of way.","pts",0,200,5,50),
        new("homeBuffer","Access","Home protection","Minimum distance between a new arterial taking and a rural home. All occupied titles remain protected.","ft",50,500,10,100),
        new("detourLimit","Access","Acceptable detour","Higher accepts a longer estimated detour before a taking. The planner estimates it from parcel width and the length crossed.","%",100,300,5,175),
        new("lossLimit","Access","Maximum land loss","Maximum cumulative share of an owner's original area a forced road strip can take.","%",0,30,1,15),
        new("landPrice","Access","Compensation per acre","Amount credited to an owner per acre of new road right of way.","$",1000,50000,500,8500),
        new("planAcres", Estates, "Neighborhood area", "Target gross acres including streets. The planner varies adjacent sites around this target and keeps each reservation within 100–500 acres.", "ac", 100, 500, 5, 250),
        new("planVariation", Estates, "Area variation", "How much neighborhood sizes can differ from the target. The area stays fixed at 100 or 500 acres and when variation is zero.", "%", 0, 100, 5, 80),
        new("planLots", Estates, "Residential lot", "Target area of each home site after the neighborhood opens. Lots adjust to the actual street frontage and building access.", "ac", .2, 1.2, .05, .4),
        new("planCrews", Estates, "Roads per review", "Maximum roads built per neighborhood in one review. The approved layout stays the same.", "roads", 1, 5, 1, 1),
        new("planLoops", Estates, "Loop preference", "Chance a side of the neighborhood uses a returning street with fewer perimeter junctions. Terrain and spacing still apply.", "%", 0, 100, 5, 60),
        new("planBends", Estates, "Street bends", "Chance of curving an eligible street. Local curve angle controls how far it bends. Failed curves can be redrawn before approval.", "%", 0, 100, 5, 65),
        new("localLength", Local, "Street length", "Scales proposed local extensions and side streets before fitting and snapping.", "%", 50, 200, 5, 100),
        new("localJunction", Local, "Junction spacing", "Minimum gap between a new intersection and existing junctions on a local street.", "m", 20, 110, 1, 36),
        new("localCurve", Local, "Curve angle", "Turn applied to a curved local proposal in a suitable outer neighborhood. Zero keeps its heading straight.", "°", 0, 35, 1, 13),
        new("turnaround", Local, "Cul-de-sac chance", "Chance of a turning circle on an eligible outer side street without a connection.", "%", 0, 100, 1, 14),
        new("minLots", Local, "Minimum new lots", "Usable lots required for an ordinary unconnected street. Through links can qualify with one lot.", "lots", 1, 8, 1, 2),
        new("branch", Local, "Side street bonus", "Favors branching off a road at least 72 m long.", "pts", 0, 80, 1, 7),
        new("blockDemand", Local, "Complete a block", "Households waiting before an ordinary street can also build its planned parallel and return streets.", "homes", 1, 100, 1, 12),
        new("localDetour", Local, "Detour threshold", "A shortcut needs a route longer than this multiple of its cost in metres, plus a neighborhood allowance.", "×", 1, 4, .1, 1.9),
        new("predictLocal", Local, "Predictive weight", "How strongly local streets anticipate upcoming demand. The remaining weight favors waiting for a shortage.", "%", 0, 100, 1, 65),
        new("localLook", Local, "Local lookahead", "How far the planner can protect a future local link. Temporary yard use can continue until construction.", "m", 0, 300, 10, 180),

        new("collectorCore", Collector, "Center spacing", "Search radius for a parallel collector near the town center. A nearby collector discourages another.", "m", 50, 600, 5, 195),
        new("collectorEdge", Collector, "Edge spacing", "Search radius for a parallel collector at the edge of town.", "m", 100, 900, 5, 415),
        new("collectorLength", Collector, "Collector length", "Proposed length relative to the neighborhood block before fitting.", "%", 60, 250, 1, 116),
        new("collectorJunction", Collector, "Junction spacing", "Minimum gap from existing junctions on a collector.", "m", 20, 150, 1, 45),
        new("firstCollector", Collector, "First collector bonus", "Favors a collector when the survey area lacks one.", "pts", 0, 100, 1, 12),
        new("promoteLength", Collector, "Through street length", "A connected local street must exceed this length to gain a collector role without widening.", "m", 60, 400, 5, 125),
        new("promoteHomes", Collector, "Nearby homes", "Minimum homes within 175 m for a local street to take on a collector role. Connectivity checks still apply.", "homes", 1, 16, 1, 9),
        new("promoteCity", Collector, "Town size for promotion", "Minimum residential buildings in town before reclassifying a through street.", "homes", 5, 200, 1, 46),
        new("predictCollector", Collector, "Predictive weight", "How strongly collector construction anticipates neighborhood growth. The remainder favors current need.", "%", 0, 100, 1, 80),
        new("collectorLook", Collector, "Collector lookahead", "How far to keep new private lots clear of a prospective collector.", "m", 0, 1000, 25, 500),

        new("arterialCore", Main, "Center spacing", "Target distance between arterial corridors near the town center.", "mi", .1, 1.5, .01, .32),
        new("arterialEdge", Main, "Edge spacing", "Target distance between arterial corridors near undeveloped land.", "mi", .2, 3, .05, 1.7),
        new("arterialLength", Main, "Arterial length", "Length relative to a block in the street survey, before the 170 m minimum and fit checks.", "%", 80, 300, 5, 165),
        new("arterialJunction", Main, "Junction spacing", "Minimum gap from existing junctions on an arterial, including a staged arterial.", "m", 25, 220, 1, 57),
        new("arterialReview", Main, "Review interval", "Minimum growth reviews between checks for building an arterial.", "reviews", 1, 40, 1, 6),
        new("arterialWait", Main, "Normal cooldown", "Reviews after opening an arterial before considering the next one at normal demand.", "reviews", 1, 80, 1, 26),
        new("arterialRush", Main, "High-demand cooldown", "Cooldown when unmet demand across districts exceeds 20 households.", "reviews", 1, 80, 1, 9),
        new("firstArterial", Main, "First arterial bonus", "Favors the first arterial once the town has 18 homes or a target of 60 households.", "pts", 0, 150, 1, 54),
        new("arterialJobs", Main, "Employment bonus", "Favors a route serving a district with at least 12 job-supported households and four additional lots needed.", "pts", 0, 250, 5, 75),
        new("arterialExtend", Main, "Extension bonus", "Favors continuing an existing arterial in the final approval decision.", "pts", 0, 250, 5, 95),
        new("arterialLink", Main, "Through route bonus", "Favors connecting to an existing road in the final arterial decision.", "pts", 0, 250, 5, 80),
        new("arterialGrade", Main, "Grade cost", "Extra cost per percentage point of grade in the final arterial decision.", "pts/%", 0, 50, 1, 12),
        new("predictArterial", Main, "Predictive weight", "How strongly arterial construction anticipates future demand. The remainder favors existing development.", "%", 0, 100, 1, 90),
        new("arterialLook", Main, "Arterial lookahead", "How far to keep new private lots clear of a prospective arterial, including widening room.", "m", 0, 3000, 100, 1500),

        new("arterialFlow", Flow, "Arterial continuity", "Credit for carrying an arterial forward on its existing bearing. The survey can continue through a compatible junction.", "pts", 0, 300, 1, 65),
        new("collectorFlow", Flow, "Collector continuity", "Credit for keeping a neighborhood route at collector level along the same bearing.", "pts", 0, 200, 1, 32),
        new("planLinks", Flow, "Local links", "How often to look for a short local street across a shared neighborhood boundary. A link must clear real road junctions and occupied property.", "%", 0, 100, 5, 100),
        new("turnPenalty", Flow, "Turn penalty", "A turn changes the driving direction by at least 45°. A through link earns credit for turns removed from the existing trip.", "pts", 0, 160, 1, 26),
        new("downgradeCost", Flow, "Road downgrade penalty", "Discourage dropping onto a lower class, including a local street taking over the end of a major road.", "pts", 0, 240, 1, 56),
        new("detourCredit", Flow, "Detour reduction", "Credit per kilometre removed from the current shortest trip between the proposed junctions.", "pts/km", 0, 400, 5, 105),
        new("joinGroups", Flow, "Network connection bonus", "Full credit for joining separate major networks. Within one network the credit scales with the share of the shortest trip on local streets.", "pts", 0, 600, 5, 270),
        new("destination", Flow, "Destination priority", "Credit for reaching another main road, employment access or a developed neighborhood.", "pts", 0, 300, 1, 65),
        new("corridorHold", Flow, "Corridor protection", "Extra reviews to protect an arterial or collector continuation while neighborhoods develop. Ordinary street holds use the Growth duration.", "reviews", 0, 480, 4, 120),
        new("throughDemand", Flow, "Through traffic demand", "Share of trip benefits counted toward a through project even if it serves no new lots. Zero disables independent through projects.", "%", 0, 100, 1, 85),
        new("routeReach", Flow, "Destination search", "Maximum distance to look for road connections beyond a short missing link. Zero disables the additional search.", "m", 0, 3000, 50, 1550),

        new("lengthCost", Route, "Length cost", "Cost per metre of proposed road. A higher value favors short streets.", "pts/m", 0, 1, .01, .14),
        new("centerCost", Route, "Distance from center", "Cost per metre from a proposal's midpoint to the town or district center.", "pts/m", 0, 1, .01, .10),
        new("jobPull", Route, "Job access bonus", "Rewards a high combined workplace influence at the midpoint of the route.", "pts/unit", 0, 2, .01, .32),
        new("link", Route, "Connection bonus", "Favors a proposal that ends at an existing road.", "pts", 0, 150, 1, 21),
        new("neighbors", Route, "Nearby home bonus", "Credit per home within 145 m of the start, up to 10 homes, after six roads.", "pts/home", 0, 10, .1, 2.2),
        new("deadEnd", Route, "Isolated dead end cost", "Penalizes a dead end with fewer than two nearby homes once the town has six roads.", "pts", 0, 150, 1, 28),
        new("continueMain", Route, "Continuity bonus", "Favors extending a collector or arterial in its current role once the town has six roads.", "pts", 0, 120, 1, 18),
        new("reserve", Route, "Reservation bonus", "Adds credit to an existing reservation. Reserved routes also have priority in conflict checks.", "pts", 0, 60, 1, 5),

        new("frontLimit", Growth, "Neighborhood limit", "Maximum neighborhoods that can place new houses in one review. Demand and usable frontage determine how many actually build.", "areas", 1, 12, 1, 6),
        new("frontScale", Growth, "Demand per neighborhood", "Divide waiting households by this number, take the square root and round up. At 240, one area can build for 1–240 households and two for 241–960.", "homes", 10, 1000, 10, 240),
        new("homesPerFront", Growth, "Homes per neighborhood", "Maximum new residential buildings per active neighborhood per review. Upgrades use existing buildings.", "homes", 1, 4, 1, 1),
        new("leadReviews", Growth, "Construction lead", "How many reviews of upcoming growth to consider when deciding whether to build streets early.", "reviews", 1, 32, 1, 8),
        new("holdReviews", Growth, "Reservation duration", "Time to hold a prospective route before releasing unused land. Approved projects retain their construction rights.", "reviews", 4, 120, 1, 36),
        new("surge", Growth, "High demand", "Unhoused households needed for more frequent street reviews and a larger lot reserve.", "homes", 1, 200, 1, 18),
        new("minDemand", Growth, "Minimum demand", "Waiting households required for an early street review or subdivision permit. Exhausted frontage can still trigger a street.", "homes", 1, 100, 1, 4),
        new("forecast", Growth, "Extra lot supply", "Percentage added to the forecast before subtracting available and committed lots.", "%", 0, 100, 1, 20),
        new("jobsWeight", Growth, "District job weight", "Weight per unserved job-supported household when dividing the lot forecast among districts.", "×", 0, 12, .1, 3),
        new("blockCooldown", Growth, "Block cooldown", "Reviews before prioritizing another subdivision with three or more roads.", "reviews", 1, 100, 1, 21),

        new("gradeCost", Ground, "Slope cost", "Street survey cost for each percentage point of road grade.", "pts/%", 0, 30, 1, 3),
        new("earthCost", Ground, "Earthwork cost", "Street survey cost per metre of average cut or fill.", "pts/m", 0, 50, 1, 5),
        new("gradeLimit", Ground, "Maximum grade", "Reject a proposed street above this grade. Road-specific design limits still apply.", "%", 1, 16, .5, 11),
        new("gradingLimit", Ground, "Maximum cut or fill", "Reject a street if the planned surface differs too much from ground height along its path.", "m", 1, 15, .5, 6)
    };

    static readonly Dictionary<string,double> values = new(StringComparer.Ordinal);
    static Tuning() { foreach (var k in All) values.Add(k.Id,k.Default); }

    public static int FrontBudget(int unmet,int scale,int cap) =>
        unmet<=0?0:Math.Min(cap,(int)Math.Ceiling(Math.Sqrt((double)unmet/scale)));
    internal static int I(string id) => (int)values[id];
    internal static bool RoadsFirst => I("roadsFirst")!=0;
    internal static bool FlowPlans => RoadsFirst&&I("flowPlans")!=0;
    internal static bool County=>FlowPlans&&I("ruralMode")==1;
    internal static bool BetterBlocks=>FlowPlans&&I("blockFit")==1;
    internal static float F(string id) => (float)values[id];
    internal static double D(string id) => values[id];
    internal static float Fraction(string id) => (float)(values[id] / 100d);
    // Preserve the scoring expressions without retaining the desktop lab's diagnostic frames.
    internal sealed record Batch(int Review,string Stage);
    internal sealed record Candidate(double Score);
    internal sealed class Breakdown
    {
        public Breakdown(Batch batch) {}
        public double Term(string label,double value)=>value;
        public Candidate Record(MapPoint start,MapPoint end,RoadType type,double score)=>new(score);
    }
}
