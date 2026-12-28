# Mil Caminos · Project County

The Windows Unreal player uses Terrain Lab's 250 × 250 mile generator,
ground materials, water and vegetation for new procedural worlds (PCW21).
To try a coastal region with roads, open **New world**, paste
`PCW21-CO-730521-50-50-50-50-R` in the seed field and select **Apply**.
Choose a starting point on land and select **Create world**.
For mountain terrain, try `PCW21-MT-360183-50-50-50-50`.
See the [Unreal guide](Unreal/README.md#generated-worlds-and-terrain-lab)
for the map settings and compatibility details.

## Play on Windows

For the separate [WorldBLD runtime lab](Unreal/Docs/WorldBLD.md), run
`Play Windows\WorldBLD Lab.cmd`. Use **1**, **2** and **3** to inspect the
loop, parcels and road. **Esc** exits the lab.

Open `Play Windows\MilCaminos.exe` for the **Unreal Engine 5.9 Windows build**.
Your existing Unreal saves use the same directory as in 5.7.1.
Keep the adjacent `UnrealPlayer` folder intact. The first launch verifies and
extracts the player. Choose **New world → Presets → Cedar Works → Create world**
for the starter town. **Cedar Coast** on the title screen starts a classic map.
Close the active tool tray and choose **Local markets** in the upper left.
Use **Neighborhood** to visit the homes or **Visit** to see a business.
For land decisions, open the government directory with **G**, select a
developed town and choose **City council**. See the [Unreal guide](Unreal/README.md)
for the Phase 5 controls and settlement examples.

See the [250-mile benchmark](Unreal/Docs/EngineComparison.md) for the comparison
with Unreal 5.7.1 and instructions for repeating the tests.

For a mountain highway, select **New world → Presets → Granite Narrows → Create world**.
Use **Next overlook** in the upper left to tour the bridge, tunnel and approaches.
At the bridge or a tunnel entrance use **Inspect bridge** or **Inspect tunnel**
for a road-level trip. Press **Space** to pause and **Esc** to return to the map.
Use **New world** to preview a region and select a county seat.
Choose **Load game** and **Show Unity originals** to open a supported county
read-only. Use **Ctrl + S** and **New save** to keep an Unreal copy. See the
[Unreal guide](Unreal/README.md) for controls, save compatibility, build
instructions and remaining work. `Play Windows\ProjectCounty.exe` still
runs Unity Classic with its existing saves.

[Download ProjectCountyLauncher.exe](https://raw.githubusercontent.com/Syntog/Project-County/main/ProjectCountyLauncher.exe)
or extract it from the repository ZIP. Select **Install game** on the first run, then
use **Play Unreal** or **Play Unity Classic** when both engines are installed.
Older builds offer **Play**. The launcher checks GitHub for the newest packaged Windows
build and updates the per-user installation automatically when the game
is closed. **Uninstall game** removes that installation and keeps your
saved games. The launcher can play an installed build while offline.

If you have an older launcher, replace `ProjectCountyLauncher.exe` once
using the download above. Keep your existing game installation. On the
next game update, the launcher checks the installed files and downloads
only new, changed or missing files. If a download fails, you can still
play the previous build.

To rebuild the launcher on Windows, run `Launcher/build.ps1`. To publish a
game update, rebuild the relevant player and commit the verified
`Play Windows` folder to `main`. The launcher uses the latest commit that
changed that folder as the build version and displays its commit message
under **What’s new**. It checks each local file against the Git blob hash
for that version. If Unity changes a packed asset file, the launcher
downloads the whole changed file. Unchanged packs stay on disk.

Run `Launcher/Tests/run.ps1` for offline update and rollback checks.
`ProjectCountyLauncher.exe --verify` tests installation, update and
uninstallation against GitHub in a temporary folder and logs progress
to `%TEMP%\ProjectCountyLauncher.verify.log`.

## Open in Unity

Open this folder in Unity Hub using Unity 6000.2.6f2. Open
`Assets/Scenes/CedarCoast.unity` and press **Play**. The scene creates the map
at runtime. A Windows build is available under `Build/Windows` after running
**Project County → Build Windows Player** in the editor.

## Create a world

This section describes Unity Classic. For Unreal, see
[Choose a starting location](Unreal/README.md#choose-a-starting-location).

Choose **New world** on the title screen. New regions measure **500 × 500 miles**
(250,000 square miles including water). The full-window editor shows the square
map between world settings and a map overview with land area and layer controls.
Choose Coastal, Plains, Mountains, Rolling Hills, Great Lakes, River Valley,
Archipelago or Mixed. Each opening starts with a fresh six-digit seed.
Choose **New seed** to roll again, or enter six digits to revisit a seed.
Rivers, Lakes, Hills and Ocean tune that landscape. Inland maps keep Ocean at 50.

**PCW20** starts with the previous landscape defaults. Choose **Advanced**
beside **Landscape** to tune one feature. Select **Pin map** before changing
a value to keep the original beside the new preview. Drag the divider to
compare the same location. Each advanced value starts at 50.

| Control | Effect of increasing it | Where to compare |
| --- | --- | --- |
| Relief | Greater elevation differences across the landscape | Peak height and foothills |
| Ruggedness | Stronger local ridges and hollows | Zoom into a sloping field |
| Erosion | Wider valley floors and gentler river shoulders | A river bend |
| Moisture | Damper turf and more fertile land | Fertility layer |
| Forest cover | Larger areas of woodland | A forest edge |
| Wetlands | More marsh on sheltered shores and low banks | A shallow bay |
| Coast complexity | More small inlets and headlands | Coastal, Archipelago or Mixed |

**Reset** returns the selected control to 50. **Landscape → Reset all**
restores the four terrain sliders and all seven advanced values. Changing
landscape also restores those defaults. Leave the settings untouched for
the short world code. A tuned world adds an `-A` group of seven three-digit
values in the order above, before any `-U` or `-R`. Copy the entire code to
share the same terrain. An inland map keeps coast complexity at 50.

Choose **Graphics** on the title screen or **Workshop → Graphics quality**
while playing. Medium and lower use a smaller forest and shadow budget.
This preference stays on the local PC. Changing it leaves the terrain,
water, land ownership, saved edits and world code intact.

**PCW19 and later** trace the coast and lake banks from the same waterline
used for construction. On **Archipelago**, follow the lighter submerged
ridges between volcanic islands. Zoom in to see rock shelves at exposed
points, sandbars in the shallows and patches of sedge and cattails on
low, sheltered banks. Each lake uses its own surface elevation.

**PCW18 and later** limit river and creek grades to 12 metres of drop
per 100 horizontal metres. Springs start farther down steep mountain
slopes. Where a lake has enough drainage, follow its outlet downstream
or trace a tributary into the lake. At a bend in **River Valley**, look
for a steep outer bank and a shallow inner bar.

Try **Plains** for wide farming districts with shallow valleys, **Rolling Hills**
for branching ridges, or **Mountains** for long ranges and low passes.
**River Valley** follows a main river across a broad floodplain.
**Great Lakes** groups inland basins around a large lake. **Coastal** has
headlands and sheltered bays. **Archipelago** spreads islands along submerged
ridges. **Mixed** transitions between several landscapes.

The survey calculates state and county counts from dry land.
**World overview** shows both totals after the survey finishes. The counts
are read-only. Oceans, lakes and rivers are excluded, and cells along a
shore count only their fraction of land.

- **States** use one per 62,500 square miles, rounded up, with two to four
  states per nation.
- **Counties** use one per 951 square miles, rounded to the nearest whole
  number, with at least four counties. A map with 200,000 square miles of
  land gets four states and 210 counties.

The survey draws states first. Each state gets at least one county, with
the remaining counties divided among states by land area. Individual counties
vary in size. Borders follow major river bends and ridges where practical,
with straighter sections on open ground. Before accepting a county the
survey checks that a seat and a starter street can fit, even with roads off.
Inland settlements favor places with a passable route to the main network.
Coastal and island worlds can have separate networks. Other sites range
from hamlets to regional cities.

Zoom in to see local sites. Use **County finder** to look up a county or
its seat by name, then choose the result to start there. With county lines
visible, click land to select its county seat.

The [offline name lists](Assets/Runtime/PlaceNames.cs) include 200 state names,
1,000 county names and 2,500 settlement names. Each list is shuffled separately
from the seed, with no repeated names within a map. State names draw on North
American states, provinces, territories and geographic features. Counties and
settlements use names selected from the [2024 U.S. Census Gazetteer files](https://www.census.gov/geographies/reference-files/time-series/geo/gazetteer-files.html).
The game assigns these names to fictional locations.

Terrain sliders can change land area and the resulting survey before
creation. Once you create a world, sculpting and construction leave the
original state and county lines in place.

Choose **Pin map** to compare another seed or slider setting with the
current one. Drag the divider to inspect differences. Toggle **Fertility**,
**State lines**, **County lines** and **Surveyed sites** independently.
Hover over a state to see its land, water and county count. Blue lines separate
states and gold lines mark counties. Squares mark county seats. Circles mark other
sites. Villages appear from 2× and hamlets from 4× when there is room.
Click a marker on the current map to inspect its limits at 16× and choose
the opening view. This choice leaves the world code and all sites unchanged.
Clicking the pinned comparison map only changes the zoom. Drag to pan.
With comparison off, hold a view at 4× or closer for a more detailed survey.
At 16× the preview samples the terrain at about 49 m intervals on 500-mile maps.
**Locate starting point** shows the dry site where the camera will open.

**Create world** keeps the approved terrain, states and counties. Open
**Overlays → Boundaries** or click a blue state name to compare state and
national totals. Select a state row to center the camera on that state.
Areas use the original survey, including partial water coverage along shores.

Zoom in on a **Plains** field to follow a shallow swale between two gentle
shoulders. On **Mountains**, look for short spurs and hollows branching off
a ridge. Along a stream, follow the bank through a bend. The world code
and location fix these shapes. Changing the zoom leaves surveyed elevation,
road grades and building suitability unchanged.
The finest elevation grid keeps its 12.3 m spacing. At that level the
renderer also samples the center of each cell so a slope follows the same
surface as the placement tool. Finer surface texture affects lighting only.
Inland settlement surveys look for a possible approach at the recommended
8% county road grade. This leaves room for local changes in elevation when
the game checks the final road profile. It can change which sites the game
selects for a new world, even with the same seed as an older world.

Choose **Regional** to start with roads or **No roads** to start with
open land. Cities can build streets in either mode. Higher fertility gives
established farms a better chance to expand where the ground is suitable.
To see the soil score at the pointer, open **Overlays → Terrain → Fertility**.

Use **Copy code** in the preview or **Copy world code** in the workshop menu.
Enter the full code on another computer to reproduce the base world offline.
For example, `PCW20-AR-440809-50-50-50-50-R` opens **Archipelago**
with regional roads. PCW11 through PCW20 codes contain the landscape, seed,
four terrain settings and any farmland or road options. State and county
counts are recalculated from that landscape.
Save the game to preserve sculpting and construction.

Follow a river inland and zoom in to see its tributaries divide into creeks and small springs.
The seed fixes every branch. The regional map shows the larger channels
so you can still read the landscape at a distance.

Mountain ranges rise through rolling foothills. Grass gives way to exposed
rock on steep slopes, while snow settles on high shelves and summits.
The highest peaks can still reach 36,000 m.

### Ground cover and materials

In PCW15 and newer worlds, zoom into a shallow field to see darker grass
in hollows and tawny patches on exposed shoulders. Look for fragments below
rock faces and a narrow strip of wet sediment between a river and its bar.
Road edges, excavations, farm boundaries and building pads interrupt the
natural cover. These changes leave the survey,
terrain elevations, water levels and construction rules unchanged.

The **Terrain Models** library supplies the E01–E08 stone and F01–F08
ground-cover families. Each has four shapes at authored metre scale with
individual variation. The player shares 168 meshes and one texture atlas.
Placement uses the seed, the terrain grid and current land use. Only nearby
patches use instanced geometry. Small details fade with projected size and
the ground material remains visible at a distance. The triangle limit for
this layer, including contact shading, is 42,000 at Medium and below and
95,000 at higher quality levels.

### Forests and wilderness

Natural woods draw on local moisture, exposure, slope and elevation.
Look for gaps along dry ridges, hardwoods in sheltered draws, coastal
pines and tropical island groves. Orchards keep their 12 m rows. The
**Terrain Models** library supplies 64 tree forms with four distance meshes
each, plus 64 forms of understory and deadwood. The largest tree has 1,998
triangles. Yard trees and individual foundation shrubs use the opaque
library meshes within the existing property batches.

Each 16 by 16 survey patch gets the same plants at every visit. Their
positions and species come from the original terrain and seed. Roots
follow the current terrain triangles during refinement. Grading clears
wild growth where the weighted change in surrounding ground heights
reaches 35 cm. Undo restores the original plants. Roads, water, building
pads, farm lanes and planted parcels use their own footprints.

The game prepares nearby trees in the background, starting near the
camera's focus. Zooming out keeps recent patches available for the
return trip. During construction, the game clears trees from the new
footprint immediately and keeps the surrounding trees visible while it
updates the patch.

The regional view uses canopy color on the land surface. Closer views
group up to 16 crowns per instance and draw individual trees by projected
size. Nearby trees have sunlit outer leaves, shaded interiors, light
passing through backlit leaves and a tiled bark normal map. Wind moves
branches and leaf tips on the GPU, with the same motion applied when
casting shadows. Bark relief fades by 100 m and motion by 360 m. The
breeze continues when the simulation is paused.

One local shadow map follows the camera focus. The game reuses the draw
commands when the view is still. Detailed shadows fade out between 215
and 390 m of camera range. Terrain, ground objects, roads and other trees
receive the shadows. More distant views rely on canopy shading, with no
extra shadow pass. The forest budget covers trees, understory, deadwood,
ground contact and shadow geometry together.

| Quality | Forest triangle limit | Shadow triangles within limit | Shadow map | Contact shadows |
| --- | ---: | ---: | ---: | ---: |
| Medium and below | 820,000 | 90,000 | 1024 × 1024 | 220 |
| High and above | 1,750,000 | 210,000 | 2048 × 2048 | 480 |

Ground cover and property meshes have separate budgets.

**PCW1 through PCW19 full codes keep their original terrain and surveys.**
PCW1–6 remain 1,000 miles across. PCW7–20 are 500 miles across.
Entering just six digits uses PCW20 with the selected landscape and default
terrain settings. To compare versions, paste an old full code into **New world**,
choose **Apply**, then **Pin map** and **Use PCW20**. The new preview uses
the same seed and terrain settings. Changes to shores, riverbeds and
valley slopes can affect settlement sites and roads. Comparing a PCW13 or
earlier code can also change the regional layout, state count and county
count. The original save keeps its buildings and edits.
Multiplayer hosts and guests need the same update. The standalone lab uses
a different scale and seed format.

**Cedar Coast** still opens the original region. **Load game** restores either
kind of save. Starting another world inside the workshop requires an offline
session and discards unsaved work after confirmation. Multiplayer guests
receive the host's world code automatically. Update all players together.

## System 01 · Land suitability

In a generated world, press **L** or open **Overlays → Terrain → Land survey**.
Point at land to inspect it. Click to pin the reading, click again to move it,
or choose **Unpin** to follow the pointer. Press **L** again to close the panel.
**Ctrl+L** still opens Load game.

The survey opens with a **50% transparent** heatmap. Select a score row
to map agriculture, housing, commerce, industry, settlement or transportation.
The legend runs from red for low suitability through yellow to turquoise for
high suitability. Turn off **Heatmap** to inspect the terrain with
the readings still visible. The separate Fertility layer shows soil quality.
Only one of these color layers is visible at a time.

The three **Map view** buttons show scores at the same point.

- **Area** shows neighborhood desirability. It accounts for surrounding
  terrain, the extent of accessible streets, households, farms and employers
  according to the selected use. Nearby workplaces have diminishing returns.
- **Property** maps local conditions. Pin a site for its live reading,
  including slope, drainage and access along connected roads.
- **Combined** opens by default with 65% area and 35% property. A desirable
  neighborhood can contain a poor lot. Check both scores before building.

Zooming keeps area desirability anchored to the same ground. A distant map
averages the land covered by each pixel. At street level finer terrain and
driveway checks refine the property layer. These views leave building and
growth rules unchanged.

Hover over a score to see its hint directly below the survey panel.
The pinned reading checks the exact site. Connected acreage measures the
reachable part of a 7.3-acre sample around that site. Steep edges and streams
can leave a flat plot isolated. A high score still requires a dry building
footprint, a clear driveway and available land.

On **New world**, Organic growth gives less fertile vacant land priority for
housing. Greater demand relaxes this preference. Unrestricted gives soil
quality little weight. Existing properties stay protected in either mode.
Old world codes use Organic. Add `-U` to the example code above for the
same terrain under Unrestricted. The world code carries the setting into
named saves, quicksaves and multiplayer.

For automatic settlements, nearby employers set the housing target. Roads
and connected towns, farms and factories supply the estimates for jobs, traffic, customers
and goods. Bridges and tunnels can shorten trips. A road passing above or
below another street gives no automatic connection or driveway access.

## System 02 · Settlement distribution

Open **Cities → City directory → County seats**. Worlds with more than 16 counties
have a search field for the county or seat name. Select a county to see its
settlements, or select a seat to visit it. The site panel shows its survey
classification, the geographic reason for its location, and its parent county.
The **Developed** tab lists settlements that already have homes.

Each county has one permanent seat. A seat stays in place even when a
neighboring town grows larger. The county panel lists the seat first and
marks each site **Surveyed** or **Developed**. A surveyed site has a name
and an outline but no homes yet. Choose **Cities → Place city** to found
a town, or let industrial demand start one. Farms cannot start towns.

The survey favors river crossings, sheltered harbors, fertile districts,
timber and low passes. Every site needs usable ground for a street and
adjacent lots. Since PCW12 the survey also tests an approach beyond the starter
street before accepting another settlement. These checks run even with
**No roads**, so the same terrain gives the same sites in both modes.

Starting limits follow usable ground along the approach. Since PCW13 the survey weighs
drainage, fertility and slope across the surrounding land. This keeps
isolated patches of soil from carving notches into a town. Limits pull
back at steep slopes and follow nearby riverbanks. Where a small creek
runs beside the starter street, a settlement can include both banks so
there is space for the first homes. The survey leaves at least
90% of each county's dry land outside these limits and keeps space for a
field where suitable land is available. This applies only at creation.
Cities can still annex land during play.

Press **L** to inspect dry land. **Unincorporated** means the location is
outside municipal boundaries. **Surveyed site** marks an undeveloped site.
**Within city limits** means a town has been founded there. Try
`PCW13-RV-004812-84-36-67-50-R` and search for **Potsdam** in County finder
to start at a seat between two streams.

In Unity, run **Project County → Verify County Seats and Rural Land** for
growth and save replay, or **Verify Settlement Approaches and Farms** for
valley, island and mountain tests. **Verify City Boundary Shapes** compares
eight settlements on mountain seed 522876 between PCW12 and PCW13. Run
the screenshot test player with `-cityBoundarySmoke` to see the same views.
The screenshot test player also accepts
`-seatSmoke` with optional `-withRoads` to check the directory, found a
seat and inspect nearby unincorporated land.

## Government and population

Press **G** or click the crest at the top left to open the government directory.
Type a state, county or settlement name and press Enter to visit the first match.
You can also follow **Nation → State → County**. The county seat is listed
first. **Unincorporated land** lists farmhouses and rural homes you can visit.
Use the names above the page title to go up a level or the target to center the map.

With the directory open, click the ground to inspect a property. You can
also click a farmhouse or home up close with your tools closed. On a
generated map, press **L** and switch between **Land survey** and
**Government** at the same pin. Open a linked place, then choose **Back to pin**
to return to the property. **Overlays → Boundaries** and **Cities → City directory**
also link to the directory on generated maps.

A surveyed site remains under county government until the town is founded.
Inside a developed city the city governs locally and the county where the
home stands provides countywide services. The city page identifies its
founding county and splits residents across all counties the city occupies.
Each county counts only the homes physically inside it, including rural homes.
State and national totals add these county counts once.

Density uses dry land in square miles. Generated counties use the same
land and water measurements as the state survey. City and classic map
breakdowns estimate the water fraction by sampling within each boundary.
The directory reads the current world and needs no new seed or save format.

In Unity, **Project County → Verify Government and Population** checks
founding, county totals and an annexation across a county line. Use
`-governmentSmoke` in the screenshot test player for a farm visit or
add `-manual` to check open land without regional roads.

## System 03 · Municipal growth and annexation

### City roads V1.2.1

Start a new game for this build. The launcher supplies the updated Windows
player. The saved game includes the city's long-term plan, construction
progress and the current overlay selections.

Choose **Cities → Place city** on dry ground with room for three homes.
The city uses suitable nearby frontage or creates a local starter street.
On generated maps, nearby jobs support growth beyond the starter homes.
Connect a food processor or processing hub to the local roads and resume
the clock. The city stops expanding when it meets housing demand.

The **arterial planner** follows existing routes across the city and
compares approaches suggested by individual neighborhoods. It looks at
connections to other districts and employers, spacing, grade and the
length of a proposed link. Long-range directions can extend beyond the
current border. Only surveyed corridors hold land clear. New city
arterials open with two lanes. A 100-foot strip centered on the road
leaves room for a future six-lane section, including the median and
verges. Homes can have driveways across that strip, with buildings behind
it. An existing local street can take on a collector role when it connects
busy neighborhoods. This keeps its geometry and existing driveways.

The **neighborhood planners** follow water, through roads, local city
phases and household density. An area can expand or split as development
changes. Neighborhoods share a forecast based on job locations and recent
growth, with about 20% extra room for upcoming demand. There is no fixed
number of neighborhoods that can be active at once. A growing area can
open a subdivision while another sells lots or considers its next streets.

Each neighborhood chooses a target lot size by sampling the **City phases**
overlay on developable land. Nearby homes and demand for housing influence
the choice. A sustained change in the area can change the standard for the
next project. Existing subdivisions keep their original target.

The planner fits entire rows to a short extension, a complete block or a
pair of blocks. It divides remaining space between neighbors. Normal lots
stay within 10% of the target. For example, a six-acre neighborhood normally
has lots between 5.4 and 6.6 acres. Bends and constrained row ends can have
exceptions. A later road acquisition may also reduce an existing property.

The city reserves the exact lots and streets together, then checks every
driveway and property again before opening all streets in a project. If a
layout overlaps other properties, leaves fragmented rows or crosses a river,
the planner tries another location. Surface streets and lots must clear
the mapped channel and bank even where a road or low water hides the river.
Existing bridges remain available for travel. City limits can include water.
The street and property checks apply on both sides of a municipal line.

When there is sustained demand, the city can revisit unused frontage in
a finished block. On ordinary streets it can try the next smaller house
template beside an existing property. Surveyed streets keep their lot
standards, even when demand is high.

Once all its streets open, a project can sell lots. A sale only counts
against the assigned lot. Another building on the same road has no effect
on that count. Flooded lots remain unavailable until a new survey clears
them. When the player removes an unused street, only lots that depend on
the removed street lose their reservation. A neighborhood that repeatedly
runs out of frontage can share demand with another area connected to the
same jobs.

### Following city growth

Open **Overlays → City growth** and combine any of the six layers.
Use **Next** to cycle the legends for the visible layers.
Hover over the map to inspect a route, neighborhood or subdivision.

| Layer | What to look for |
| --- | --- |
| Arterial master plan | Red arterials and cyan collectors. Dashes indicate future routes. Endpoint dots distinguish directions, plans, reservations and open roads. |
| Neighborhoods | Actual property and subdivision boundaries. Each label sits on a lot in its neighborhood. Colors repeat in larger cities. |
| Subdivisions | Planned, approved and building projects, then vacant, occupied and unavailable lots. Zoom in and hover for the target, average and individual acreage. |
| Neighborhood street plans | Future local streets and collectors, with the streets of individual projects colored by stage. |
| Development pressure | The same properties colored by forecast need after usable vacancies and approved construction. Unclaimed countryside stays clear. |
| Future widening | Blue land reservations with the future edges of planned and two-lane arterial sections. |

Overlay visibility does not affect the simulation. A paused map shows
the latest survey. Traffic-based widening, construction budgets and
roundabouts are outside this version.

### How the city chooses a street

Cities usually fill vacant lots first. They can open a side street before
development stretches too far along a main road. Where space and demand
allow, a parallel street and a return connection can complete a block.
Outer neighborhoods can have curved streets and cul-de-sacs. The city
checks slopes, water, existing properties, city limits and room for new
homes before building.

An established neighborhood periodically checks for two buildable lots
beyond the home about to go up. It checks twice as often and looks for
three spare lots when many households are waiting for jobs-based housing
or when a placed city has absorbed substantial growth in existing buildings.
Overlapping driveway options count only once. A shortfall can bring a
planned street forward. An incomplete survey alone cannot trigger a road.
If the last street just opened and its neighborhood still has a good
supply of lots, the city gives them time to fill. It can still close gaps
between streets, open approved subdivisions or respond to a shortage.

If a selected lot fails its final checks, the city can try three other
sites in that review. With no usable lot it searches for streets, including
short branches, before falling back to expansion or redevelopment. Scheduled
housing upgrades near jobs can still happen in a growing neighborhood.

The city can finish a through street even where the last stretch adds no
lots. It measures the trip along existing roads and weighs the detour
against road class and neighborhood density. Intentional turning circles
remain dead ends. The planner checks junction spacing after snapping each
street, including the sides of a complete block.

If frontage runs out, the city can split a large block in a denser
neighborhood and check more approaches farther from the center. For
important connections it can acquire part of a yard while keeping the home
and its driveway. A collector or arterial can displace one home if the
building or access is in the way. The unused land becomes available for
new lots. Skyscrapers remain visible when placed cities run out of options.

With regional roads enabled, nearby cities can jointly request a county
road or a state highway across county lines. This requires a reachable
approach in both cities and a clear route between them. Existing public
connections, farms and terrain can rule out a new link.

Open **Overlays → Roads → City street plans** to see what a city is considering.
Hover over a proposal to see its purpose and any reserved width.

- **White** shows built roads. Enable **Road network** alongside this layer
  to see road types inside the white outlines.
- **Red** marks proposed arterials, **orange** collectors and **yellow**
  local streets. **Green** highlights the next candidate. The city can
  change its choice when it checks the route again.
- **Blue** marks land held clear of new development for collectors and
  arterials. Local proposals leave the land available until a subdivision
  receives its construction permit.

Hiding the overlay leaves the street plans and reservations in effect.
After you add a road or reshape the terrain, let the city finish its
next growth review. It checks whether reserved routes still fit and
looks for ways to connect to the new streets. With the clock paused,
the overlay shows the last survey.

To try this on level ground, place a factory plaza beside a short street
away from farms and existing towns. Watch the city fill the first lots,
then compare its street plan with **Overlays → City phases** as it grows.
The planner varies block length and depth with local lot sizes and leaves
extra depth around employment sites. Its commercial frontage estimates
do not create stores or simulate shopping trips.

New detached homes draw from 42 designs. The ten original ranches are
joined by eight cottages and bungalows, eight ranches and split-levels,
eight two-story homes and eight mobile homes. The game keeps each building
at its modeled size and checks the usable frontage, depth, property
boundary, grade and driveway access. Wide sites favor broader houses.
Mobile homes are most common on small lots, with their selection weight
tapering to zero at 0.4 acres. The three side carports each reserve an
additional 3.2 metres of frontage.

New construction keeps its
design, dimensions and story count across saves and multiplayer sessions.
If no catalogue design fits, a compact procedural house can still occupy
a suitable site.

Zoom in to see the detailed exterior. At neighborhood and city scales the
game switches to lighter meshes with the same rooflines and textured walls.

Select a developed city to see its population, area and county breakdown.
Cities can annex adjoining land after repeated growth reviews find no room
for additional lots. An established city can compare up to four adjacent
areas for usable frontage or a feasible extension before adding one compact
area. When that expansion depends on a new street, the city checks and
opens the connection before selling another lot. If development fails there,
the city can try another side. A county line can run through a city. Each residence
counts in the county where it stands, including farmhouses. Annexing a farm
leaves its owner, fields and access intact.

- **Expand city** lets you draw additional land on the map. Start inside
  the current border and click at least two more corners around the adjoining
  land. The outline closes automatically. Gold highlights the added area.
  Use **Backspace** or **Undo corner** to remove the last point, then
  **Apply expansion** to accept the preview. **Esc** cancels the edit.
  Up to 64 corners are allowed. The city must stay connected, without
  enclosing gaps or taking land from another city.
- You can expand an autonomous city without claiming it. For a claimed
  city, the controlling player can draw an expansion even with requests
  blocked. Applying the outline replaces any pending annexation request.
  Roads, buildings and farm ownership stay in place.
- **Claim city** puts boundary changes under your control. Local streets,
  homes and upgrades can still develop inside the city.
- **Survey new land** starts a review immediately. **Review annexation**
  opens a pending request. Select parcel groups in the list or on the map
  to adjust the outline, acreage, affected properties and estimated housing.
- **Approve** adds the selected land. **Defer** keeps the request available
  for later. **Reject** leaves the existing line in place. A competing city
  cannot take land already inside another municipality.
- **Block requests** pauses annexation. **Allow requests** resumes it.
  **Release city** restores autonomous decisions.

Saves retain street plans, claims, deferred proposals and approved limits.
A multiplayer host checks each boundary decision. A guest claim follows the
same local game profile on rejoining. The host can manage the city offline.

Run **Project County → Verify Municipal Growth and Annexation** in Unity
for the simulation, save and multiplayer checks. Use `-municipalSmoke`
in the screenshot test player to exercise the city controls and inspect
the street plan and growth overlays. Add `-barneveldPlan` to capture the
development of Barneveld with regional roads, rural properties and farms.
Use `-municipalSmoke -franklinvilleBank` for views of fresh development
beside the river at the original camera position.

**Project County → Verify City Growth on Capture Seeds** runs 180 reviews
in Harrell and 400 each in Barneveld and Highland Park. It starts fresh
games using the original world codes. Harrell uses the captured center and
regional farm network. The other two runs use the original surveyed sites.
These comparisons use sustained demand from the earlier captures in the
test player. For the current economic rules run the test player with
`-cityGrowthSmoke -groveton` or `-cityGrowthSmoke -franklinville`. Both
reconstruct the terrain and introduce jobs on the connected road network.
The Franklinville check in **Verify City Growth** also reconstructs all
four street alignments from the river capture and grows a settlement
on the curved street beside the river. Four employers put pressure on
the same bank. The test checks that an existing street can extend from
an open end included in an annexation and the river stays clear.

In the screenshot test player, `-cityGrowthSmoke` runs Barneveld for 800
reviews with the normal frame budget. Add `-highland` to run Highland Park,
`-harrell` for the 180-review regression or `-barneveld` for 300 reviews.
Add `-growthTrace` for a log of construction, boundary checks, demand
and failed neighborhood surveys. Run the test player with `-cityPaceSmoke`
to check that both established and new cities grow at 10× on a 100-city map.

F9 includes the following data even with **Include map** and overlays off.

- `city-development.json` records the citywide plan and its review number,
  neighborhood outlines and activity, subdivision stages, streets, permits,
  priorities, rejected routes and demand forecasts. The queue gives deferred
  projects priority zero. Each project records its size target, surveyed
  lot boundaries, access street, occupancy, exceptions and blocked sites.
  `neighborhoodAreas` contains the properties shown on both overlays.
  `districts` includes the wider land searched for future streets. The
  forecast tracks demand redirected between connected neighborhoods.
  The ground checks report the river setback and counts of rejected
  routes near channels, wet road edges and steep cross slopes this session.
  The file includes stage names, active overlays, recent planning time,
  the longest individual step and time spent on each planning task.
  Up to 48 recent changes show how the planning areas evolved and
  why projects advanced or were deferred. Long-vacant projects are flagged
  separately so useful empty lots stay in the supply count.
  Planning times exclude the intervals between simulation steps. During
  a review, compare `planningWorkMs` to `reviewElapsedMs` to see how much
  of the elapsed time the planner used. The capture includes the current
  activity, progress in steps and any wait for a parcel survey or restart.
  Host captures include the local review history.
- `report.json` includes each city's last 12 reviews in `cityQueues`.
  It distinguishes approved lots from cached frontage fits and failures.
  Each review shows the household load before construction, the street
  decision, verified spare lots, retries and final failures. A reserve
  target of zero means the city skipped that check. Unmet households
  of −1 indicates a placed city with no fixed job-based housing target.
  Review times include waiting for workers and frames.
- `city-roads.json` (schema 2) retains the latest review, actual street
  attempt, reserve check and final placement failure. Each review groups
  rejected lot checks by stage and reason. Up to eight samples identify
  the street, side, distance along it and map coordinates. Counts include
  repeated checks of the same site. Final failures take priority.
  The file also records city centers, street IDs and geometry, open
  ends, density, boundary pressure, recent surveys and sample locations for
  rejected projects. A gap of −1 means no other frontage road was found
  within 200 m. A nearby road may still be unsuitable for connection.
  History starts when the host creates or loads a game.
- `block-planning.csv` lists block bounds, surrounding roads, access and
  land area. The coverage column distinguishes completed inspections from
  pending or skipped ones. A capture checks nearby blocks first.

## System 04 · Regional road networks

Open **New world** and choose **Roads → Regional**. This is the default for
fresh maps. Pick a settlement marker to choose your opening view or start
at the county seat closest to the original starting point. **Create world**
surveys the whole network before play. **Back to setup** cancels the survey.

- Approaches from similar directions can share the last stretch into town.
  A route from another direction can still meet Main Street separately.
  Where a regional road continues into a street, the approach curves to
  follow the street's direction before it reaches the first block.
  Intersections with several branches keep their separate turns.
  A few larger towns have a divided bypass. Players build the first interstates.
- The survey traces actual junctions and tries gravel links, switchbacks and
  alternate river crossings to connect isolated towns. A bridge passing
  over another road provides no turn between them. Where crossings are
  impractical, islands can have their own network serving local farms.
- On mountain climbs the planner leaves straight approaches to bridges
  and rounds changes of direction. Minimum design radii are 18 m on
  gravel roads, 28 m on paved county roads and 44 m on regional highways.
  The planner checks the grade again after fitting the curves.
  Up close, a sloping roadbed joins each shoulder to the hillside.
  Bridge spans and tunnel interiors stay clear of the fill.
- Field roads follow the local terrain and soil. They can branch, turn
  along a field edge or end at a single holding. A road by itself
  leaves room for open country. Use **Cities → Place city** to start homes
  and growth on suitable frontage at a surveyed site or elsewhere.
- Open **Overlays → Roads → Road network** for the road colors. Turn on
  **Bridges and tunnels** to highlight structures. Zoom out to trace routes
  between towns or zoom in to see individual intersections.

The final `-R` in a PCW6 through PCW20 code includes roads. It follows `-U` if land
conversion is unrestricted. Switching to **No roads** preserves terrain,
county lines and settlement sites. Older codes keep their original settings.
Loading a save preserves the exact road layout, including removed segments.
To apply the new routing to an older regional map, create a fresh world
with its full code. Save the new game separately to keep both layouts.

Run **Project County → Verify Regional Roads** in Unity to check access,
player-founded cities, bridges, saving and multiplayer. **Verify Regional
Road Landscapes** and **Verify Regional Road Water Clearance** cover additional
seeds and terrain settings. Use `-regionalSmoke` in the screenshot test
player to check setup, cancellation, map views and overlays. **Verify Mountain
Road Capture** checks connectivity and branch variety on
`PCW6-MT-255011-50-50-73-50-08-R`. Use `-mountainRoadSmoke` to inspect the
Coldfield, Hazelford and Larkton approaches on that map.
**Verify Mountain Switchbacks** measures curve radii and changes of
direction on `PCW6-MT-180129-50-50-100-50-08-R`. Use `-switchbackSmoke`
to inspect both the road surface and its overlay.
**Verify City Road Entrances** checks the four approaches at Coal Hollow
and samples gravel shoulders against the land mesh on
`PCW6-MT-994664-50-50-100-50-08-R`. Use `-roadEntrySmoke` to inspect
the street grid, road overlay and gravel climbs from the downhill side.

## System 05 · Agricultural development

Choose **New world → Roads → Regional** to start with working farms. The
survey distributes holdings across the region, then checks outlying sites
for soil, slope, water, city limits and available land. At creation it
budgets up to 1,800 roadside farms and 100 outlying farms. A difficult map
can support fewer. Those budgets apply only to the initial survey.

**Automatic farms** starts off in new worlds. Regional maps still include
starter farms. Turn on **Farms → Automatic farms** to let new holdings form
and existing fields expand as you play. Saves remember this setting. A map
started with **No roads** needs a suitable public road before farms can appear.
Existing holdings retain their location, land use, boundaries and access when
a save is reopened.

- Nearby farms can share a gravel road and branch off before the farmhouse.
  The survey weighs new road length, grades, crossings and the spacing of
  entrances. A separate route can still win when terrain makes it cheaper.
  The lane and farm appear together once the route connects without
  displacing a neighbor. Existing roads stay in place when loading a save.
- During play the host plans new fields in the background. It checks the
  proposed land and road access again before adding the field. Pausing or
  disabling automatic farms stops new holdings and field expansions.
- Use **Farms → Remote farm** to visit a farm with a gravel connection.
  **Visit farm** and **Next farm** cycle through all holdings. Pin a field
  to see the farm's acreage by land use, road access and operator. The
  **Farm parcels** overlay traces field boundaries.
- A field can be split by a public road if usable access remains. Both
  pieces belong to the same farm. Growth pauses when access is lost.
  Annexing farmland leaves the existing farm in operation.
- To establish another farm, select a wheat field, pasture or orchard of
  at least five acres and choose **Divide into a new farm**. The new yard
  needs road access, and the original yard needs a working field. Use
  **Manage together** to pick a second farm on the same network. The two
  farms share an operator and keep their own yards and parcels. The host
  manages divisions and operators in multiplayer.

In Unity, **Verify Shared Farm Roads**, **Verify Regional Farms**, **Verify Mountain Farms** and
**Verify Farm Multiplayer** check connected lanes, steep grades, water
clearance, acreage, ownership, saving and guest synchronization. Run the
screenshot player with `-agricultureSmoke` to inspect a remote farm, its
yard, the public junction and neighboring fields. Use `-farmPaceSmoke`
to measure 2,048 frames while panning and zooming a coastal map with
automatic farms running at 3×. Add `-denseFarms` for a larger population
of farms on the same map.

## Save and load games

**Start a new game after each update.** Saves require the same game build
that wrote them. Other builds' saves remain on disk, and each build has
its own quicksave. To revisit a landscape, enter its full world code.

Choose **Save game** in the upper-right workshop menu or press **Ctrl+S**. Give the
game a name, or leave it blank for a dated name, then choose **New save**.
Use **Overwrite** to replace an existing named save. **F5** updates a
separate quicksave. Both kinds of saves keep one **Previous copy**.

Choose **Load game** on the title screen or in the workshop menu.
**Ctrl+L** opens the same list, newest first. A load in the workshop asks
for confirmation before replacing the current game. **Esc** goes back.
The simulation pauses while either menu is open in single player. If you
saved while paused, press **Space** after loading to resume at the previous speed.
In multiplayer the host saves and loads for everyone, and the simulation
continues while the host browses. All players need the same build.

Saves include the world code for generated regions, edited terrain, water,
roads, bridges, tunnels, boundaries, towns, homes,
farm parcels, rural properties and private drives, growth timers, automatic
farming and rural home settings, simulation time and speed,
camera position and map overlays. Loading returns you to Explore and clears
undo and redo history.

Use **Open save folder** to find the local files. Each `.county` file
contains one game. Copy it to the same folder on another PC and choose
**Refresh** to load it there. Windows stores them under
`%USERPROFILE%\AppData\LocalLow\Project County\Project County Terrain Workshop\SaveGames`.
The `.county.bak` files are the previous copies.

## Controls

### Signal interface

- The bottom toolbar has **Terrain**, **Roads**, **Water**, **Cities**, **Farms**
  and **Measure** tabs. Click the selected tab again to close its tray and stop using the tool.
  Press Esc to dismiss an open panel or cancel a tool.
- **G** opens the government directory. **L** opens the land survey on
  generated maps. Both let you inspect the local government at a property.
- **Measure → Distance** starts with a click on the map. Move the mouse to read
  straight-line miles, feet, compass bearing, elevation change and average grade
  between the two points. Click again to keep the reading on the map.
- **Measure → Area** uses a left drag between opposite corners. Release to keep
  the rectangle. The readout gives acres, east–west and north–south dimensions
  in feet, square feet and perimeter. Large areas also show square miles.
  Both tools use horizontal map measurements at any zoom. Pan, rotate or zoom
  to inspect a result. Start another measurement to replace it, or use **Clear**
  or Esc. Measurements are local to your view and disappear when you change tools.
- **Overlays** (O) opens a horizontal category bar. Choose a category to
  toggle individual layers in the panel on the right. Dots mark categories
  with visible layers. The number beside **Overlays** counts active layers.
  **Clear all overlays** affects only visibility. **Farms → Automatic farms**
  controls growth.
- **Overlays → City phases** shows the planner's transition from dense
  centers in red to rural fringes in cyan. The tint is 50% transparent.
  Keep the panel open and point inside a city to see the target lot size
  at that location. Connected workplaces and nearby housing can create
  several dense centers in the same city. Housing influence updates in
  groups of eight street households and when buildings gain units.
  New lots follow the changing pattern. Existing lots keep their boundaries.
  City phases, fertility and land suitability share the ground tint, so
  switching maps keeps the scale readable.
- **Overlays → Water** highlights shorelines and colors local water from
  shallow to deep. Zoom in on generated worlds to see the depth colors.
- **Space** or the pause button stops water flow and automatic growth.
  Resume at the previous speed, or choose 1×, 3×, 5× or 10×. Hover over a
  speed to see elapsed simulation time. Everyone in multiplayer needs the same game version.
  Only the host controls speed, pause, farm automation and saves.
- Workshop construction is free, so the treasury reads **Unlimited**.
  The population estimate uses 3 residents per house or farmhouse, 6 per duplex,
  24 per apartment building and 120 per tower. It updates with the map.
- The upper-right menu holds save, load, view and terrain history controls.
  The people button beside it opens multiplayer.
- Right mouse drag orbits. Middle mouse drag or WASD pans. Scroll to zoom.
- On the minimap, click to jump, use + and − to zoom, or expand the map
  from its upper right. The target returns to the starting point. Click N or press Home
  to fit the full region.
- The classic **Cedar Coast** map has 10 counties and 35 named city areas.
  Click a county or city name in the top bar to open its details.
  **Overlays → Boundaries** toggles map boundaries.
- At local zoom, choose **Raise**, **Lower**, **Smooth**, or **Flatten** and
  drag over the ground. Set the radius and strength in the brush panel.
  Hold Shift to reverse raise or lower. The **Sample** button in Flatten
  picks an elevation from the ground.
- **Contour lines** toggles the topography overlay. Ctrl+Z and Ctrl+Y undo
  and redo individual strokes.
- Open **Workshop → Debug → Block development lab** or press **F8**.
  Click inside an enclosed road loop, or open the lab with an existing
  planning selection. Press **Home** to fit the block again. The lab pauses
  single-player games. In multiplayer the session continues and the preview
  stays local. **Esc** or **F8** leaves the lab and discards the preview.
  The lab never reserves lots or changes the automatic growth rules.
  - **Layout** sets target acres, size variation, depth relative to width,
    setback in feet, setback variation and the chance of trying a rear lot
    where a driveway can fit. **Local phase** uses city targets with a rural
    fallback. **Manual** sets the target everywhere. Targets may be limited by
    available land, house size, terrain, access and other properties.
  - The seed stays fixed until you change it. Choose **Pin as A**, edit B,
    then switch between the two to compare coverage and lot count.
    The pin belongs to that block and clears when its land changes.
  - **Roads** controls where new driveways may connect. **Checks** shows land
    use, access issues and rejected attempts across the different road orders.
    **Lots**, **Access** and **Houses** switch map views. House previews leave
    the real trees and ground cover in place. The same 5 km width and depth
    limits as the planning inspector apply.
  - In **Files**, give the visible settings a name and choose **Save preset**.
    **Export report** adds the block, road geometry, lots, building and access
    details, coverage and checks. Use **Open folder** to find the JSON in
    `Documents/Project County Block Lab`. Duplicate names get a numbered copy.
    To import a preset or report, put it in that folder, choose **Refresh** and
    click the file. You can also **Copy preset** or **Paste JSON**.
    Import runs the settings against the selected land. Road exclusions apply
    only to the matching block. The report's geometry is for inspection.
- **F9** saves a local debug ZIP in `Documents/Project County Debug Captures`.
  It contains a screenshot, a diagnostic view for the active tool, recent
  Unity logs, up to 30 seconds of frame timings, and game and multiplayer
  state. Press **Shift+F9** to add a note or include the current map in the ZIP.
  In the lab the ZIP includes `block-lab.json` with the displayed trial or the
  current settings if no trial is ready. Use **Open crash reports** in the
  launcher after a crash.
- **F10** saves one image with
  the HUD view on the left and the same view without the HUD on the right
  in `Documents/Project County ScreenCaps`. Both archives group images by
  build ID and title, with the release date recorded in `build-info.json`.
- Choose **Water**, aim the floating source ball at a depression, and hold
  the left mouse button to pour. Releasing stops the source and lets the water
  settle or spill downhill. Cut a channel below sea level to connect a dry
  basin to the ocean. **Test wake** opens a local ocean demo.
- Choose **Roads** and click a road image in the palette. Hover over a road
  to see its full name and width. The buttons above the right end of the
  palette control the shape. **Straight** uses two clicks. **Curved** uses
  a start, curve control point and end. **Parallel**
  follows the selected segment's alignment at the centerline spacing set in the panel.
  Move to the desired side and click to build. Snap to the centerline
  anywhere on an existing road. At-grade crossings and branches form
  junctions. End-to-end joins align the new bend with the existing road.
  Straight and curved placement continue from the last segment's endpoint.
  Right-click to cancel an active placement.
  The blueprint shows pavement, rock cuts in tan, and embankments in green.
  The cursor box shows the grade and total turn with recommendations for the selected road.
  Amber marks an advisory and red marks a blocked placement.
  The eraser (**Remove road**) deletes a segment and releases its terrain grading.
- The buttons above the left end of the road palette select **Auto**,
  **Surface**, **Bridge** or **Tunnel**. Use + and − to change bridge rise
  or tunnel depth. Page Up and Page Down adjust elevation in 3 m steps.
  Hold Shift for 1 m steps. **Overlays → Roads → Bridges and tunnels**
  highlights these structures.
- Choose **Place city** and click dry, mostly flat ground. Towns use surveyed
  limits or receive a starter boundary on unincorporated land. They can
  extend player-built roads or start their own street network. When land
  runs short, houses can upgrade to duplexes, apartments, then skyscrapers
  on the same lots. Select the town to see its building counts and boundary.
- Open **Overlays → Planning → Land Utilization** and click an enclosed
  block in Explore. The inspector reports the percentage of land inside the
  roads already in use or allocated to planned properties. Blue shows
  proposed lots, green shows developed or farmed land, yellow marks unallocated
  land near a road and orange marks narrow or inaccessible remnants. Turn on
  **Planned Properties** to see individual boundaries.
- Inside city limits the planner compares roadside layouts with rows fitted
  to the full block. Deep blocks can fit a rear home with its own driveway
  between two street lots. Vacant lots can absorb adjoining gaps within the
  local acreage range. Occupied parcels stay in place. The survey can plan
  blocks over 100 acres, and the overlay shows outlines only for regional
  blocks over 5 km wide or deep. The block survey allocates lots within
  existing roads. Cities plan new streets separately.
- Choose **Cities → One World Trade Center** and hover over clear, level
  ground beside a local street. Allow about 84 × 84 m for the property.
  Click when the outline turns green to place the tower facing the road.
  Press **Esc** to leave placement mode. Each landmark keeps its own lot
  when saved. Cities never build it automatically, and it adds no jobs,
  residents or housing demand.
- Choose **Cities → Rural homes** and click beside a road in the countryside
  or on the outskirts of town. The side you click determines which side of the road the house
  occupies. Try **Roadside** for a short driveway, **Deep lot** for a
  house across a meadow or **Rear lot** to leave room for smaller homes
  on either side of its entrance. **Two homes** puts two residences and
  separate drives on one property. Hover over the land to see the shared
  boundary and acreage. Private drives do not create public road frontage.
  **Automatic homes** starts on and operates independently of farms.
  Towns also try these layouts on open outer streets. Entrances can be
  staggered across the road and a home can sit well back from its entrance.
  Selecting a town outlines each property once. The property access overlay
  follows the actual drives, including both approaches to a shared lot.
  Existing homes keep their locations when you load a save.
  Switch **Automatic homes** off for manual rural placement only. In multiplayer the host controls
  rural growth and placement.
- Farms can have several fields beside the yard or across a road. Click
  a farmhouse or field with **Farms** open to inspect it. See System 05
  for automatic gravel access, land use and farm management.

Water flow runs on a background worker and settled tiles stop stepping.
The host owns the water state in multiplayer. Lakes and channels retain
their water levels in terrain saves. Run **Project County → Verify Water**
for the basin, volume conservation, idle, save, and multiplayer checks.

## Factories and local housing demand

Pause and draw a local street on level ground with room for homes.
Open **Cities**, choose **Factory** or **Factory plaza**, and click
beside the street when the parcel outline turns green. Resume at 10× to
watch the first households move in. The first home establishes a settlement.

Farms grow independently and can supply jobs to an existing settlement.
They no longer start settlements. A factory or factory plaza can start one
when its center is at least 300 m from every farmhouse, using the farm reach
below. This rule applies only to automatic founding. **Place City** still
works on suitable nearby land, and existing settlements keep their homes.

| Workplace | Housing demand | Peak desirability | Reach |
| --- | ---: | ---: | ---: |
| Farm | 3 households | 22 | 300 m |
| Factory | 32 households | 56 | 650 m |
| Factory plaza | 160 households | 92 | 1,100 m |

Homes need dry, buildable lots with a road connection to work. Select an
automatic settlement to compare household count with local demand. If
growth stalls below the target, check **Overlays → Roads → City street plans**
and look for dry land with access to jobs. You can also connect that land
yourself. Once the target is met, nearby jobs can raise it.
The live classification follows estimated residents from
homestead through megacity. High demand can support duplexes, apartments
and towers.

## Extending the map

**Project County → Verify Land Suitability** checks seed replay, slope, soil,
water, connected ground, road access, growth policies and saved property use.
Run the screenshot test player with `-landSurveySmoke` to exercise the Signal
controls, verify the 50% tint against a reference pixel, switch all six
layers, and check regional road updates. It writes four views to `Build`.

Run **Project County → Verify Generated Worlds** to check seed compatibility,
map coverage, consistent terrain in different traversal orders, saved edits,
and joining a seeded host. The Windows build runs this check automatically.
The `-worldSmoke` option in the screenshot test player exercises the preview,
regional detail, overlay controls, streamed tiles and switching maps.
Its fixed camera comparisons use the original PCW13 landscapes. To inspect
one specific landscape, run `-worldSmoke -worldCode PCW18-RV-360183-50-50-50-50`.
Use a PCW11 or later code without `-R`. The player writes the terrain,
survey and opening views to a folder named for the code under `Build`.
Use `-setupSmoke` to check new world defaults and upgrading a legacy preview.
Run `-shoreSmoke -worldCode PCW19-AR-440809-50-50-50-50` to check an island
channel at different zoom levels and graphics settings. Use
`PCW19-CO-360183-50-50-50-50` for the bay, headland and saved waterfront lot,
or `PCW19-GL-360183-50-50-50-50` for an inland lake and its outlet.
For matched zoom views, run the screenshot player with
`-detailSmoke -worldCode PCW18-PL-360183-50-50-50-50`. Replace `PL` with
`MT` for the mountain site or use a prefix from `PCW14` through `PCW17` for older terrain.
The test checks the visible mesh against the site elevation at each zoom,
leaves the area, then returns to the same camera position.
For riverbanks and submerged beds, use `-valleySmoke -worldCode PCW16-RV-004812-84-36-67-50`.
Use `PCW16-MT-360183-50-50-50-50` for a mountain gorge or
`PCW16-GL-742196-80-100-50-50` for a lake outlet. Replace `PCW16` with
`PCW15` to capture the same locations before the valley pass.
Use `-riverFixSmoke -worldCode PCW17-CO-147850-50-50-50-50-R` to inspect
five Coastal river views with contours. Replace `PCW17` with `PCW16` to
compare the same locations in the previous generation.
Use `-mountainRiverSmoke -worldCode PCW18-MT-608831-50-50-50-50-R` to inspect
six mountain river views. Replace `PCW18` with `PCW17` to compare stream
grades and the locations of headwaters from the same camera positions.
Use the same option with `PCW18-AR-440809-50-50-50-50-R` to see the two
Archipelago lakes and their outlets.
For ground cover, use `-materialSmoke -worldCode PCW18-PL-360183-50-50-50-50`.
The test hides the tree meshes, checks a field and tile boundary, grades
a lot, builds a street and verifies the saved result at Ultra and Medium.
Use `PCW18-MT-360183-50-50-50-50` for cliff and talus views and
`PCW18-RV-004812-84-36-67-50` for the bank and terrace. The log reports
nearby instance and triangle counts for each view.
For forests, run the test player with
`-forestSmoke -worldCode PCW18-RH-360183-50-50-50-50` at 1920 by 1080.
This captures eleven views including a forest road, grading before and
after reload, and a planted orchard. It checks each frame during road
and factory construction for temporary loss of nearby trees.
Add `-forestMedium` for Medium or
`-forestCensus` to independently count a million tree placements inside
the overhead view. For timing, use `-forestProfile` in a separate run.
It repeats a 480-frame descent, turn and return three times with frame
limiting disabled, logging the 95th percentile and worst frame times.
Counts cover submitted forest geometry. The profiler reports the peak
of each counter independently. It excludes property and ground batches.

The packaged Windows player can also run the route offline. From
**Play Windows**, use the following PowerShell command.

```powershell
.\ProjectCounty.exe -batchmode -terrainBenchmark -screen-width 1920 -screen-height 1080 -screen-fullscreen 0 -screen-quality Ultra -logFile "$env:TEMP\ProjectCounty-Terrain.log"
```

Use `-screen-quality Medium` for the lighter setting or add `-denseForest`
to set Forest cover to 100 on the PCW20 Rolling Hills fixture. The player
creates the world, builds a test road, grades a lot and flies three passes.
It reloads the edited map from memory and exits. The log records generation
time, frame times, tree and canopy counts, shadow work and frames over 50 ms.
This check leaves named saves, quicksaves and graphics preferences alone.

Add `-forestLightProfile` to the normal forest test for 120 uncapped
frames at each of five fixed views. The log includes frame times, shadow
triangle counts and the number of casters. The trail test compares
rendered pixels over time and with shadows disabled for a single capture.
It checks that nearby wind and shadows render, and that distant views
submit no detailed tree shadows.

To measure tree loading, run the test player at 2560 by 1385 with
`-forestLoadSmoke -worldCode PCW18-MT-886430-50-50-50-50-R`.
The test records how long the forest takes to reach 50% and 90% of the
settled tree count during a zoom, a pan and a return to a recent view.
It also checks for missing trees during repeated parcel updates with
the camera still. Terrain diagnostics include the number of cached and
pending forest patches, individual trees, grouped crowns, triangles,
draw calls, shadow casters and shadow triangles.

Run the test player with `-signalSmoke` to exercise all six tabs, seven road
types, formation and structure controls, overlays, speed, minimap and menus.
It writes screenshots to `SignalShots` next to the test player.
Use `-measureSmoke` to check map picking, distance, acreage, pinned results
and clearing. The two in-game screenshots are in `Build/world-measure-*.png`.
Use `-labSmoke` or `-labSmoke -curved` to check the Debug menu, layout controls,
comparison, 3D homes, file round trips and ZIP capture. Test files stay under
`Build/Block Lab` and screenshots use `Build/world-lab-*.png`.

Use `-blockSmoke` to compare an enclosed plan with a fully occupied rendering
of the same lots. Add `-large` or `-curved` for the other fixtures. Screenshots
are in `Build/world-block-*.png`.

Farm parcel clipping uses [Clipper2 2.0.0](https://www.nuget.org/packages/Clipper2/2.0.0)
under the [Boost Software License](Assets/Plugins/Clipper2/License.txt).

`TerrainMap` owns world coordinates and elevations. Future features should
store `MapPoint` coordinates in meters and query `Height` or `Gradient`.
Subscribe to `Changed` for the affected sample bounds. Apply edits through
the stroke API so they participate in undo and persistence.

`TerrainTiles` generates disposable meshes for the current view. Adjacent
tiles read the same border samples. Scene transforms are relative to a
moving render origin, so persistent roads and other feature positions
should use map coordinates. Water and vegetation rendering share the
terrain view and can evolve into their own data layers.

Run **Project County → Verify Save Games** for slot isolation, recovery,
build compatibility, generated worlds, city and farm growth timing, queued water and host reloads.
Each save is a ZIP containing `info.json` for browsing and a checksummed
`map.json` for the full game. The save stores edited elevation samples
separately from the base terrain.
Run **Project County → Verify Terrain Data** to check cross-tile edits, history,
and persistence after changes.

## Multiplayer

Open **Multiplayer** and choose **Host map**. Friends on the same network
or VPN enter the host machine's address and port, then choose **Join map**.
Use port 7777 unless you need another port. The host may need to allow
the player through the Windows firewall on that network.

The host owns the shared terrain. Joining downloads its current state.
Brush updates stream through the host as you drag. Everyone needs the
same game build. The host controls shared undo, redo, and map saves. The camera
and brush settings are local to each player. This is a direct connection
for trusted peers.

Run **Project County → Verify Multiplayer** to test a host and two
clients over loopback. Future build tools should submit commands to the
host and replicate the resulting authoritative changes.
