# Mil Caminos on Unreal Engine 5.9

This Windows preview opens the working county simulation in an Unreal game window.
Start `Play Windows\MilCaminos.exe` in the repository. The neighboring `UnrealPlayer`
folder holds the package and its manifest. The preview includes its own .NET runtime.
It does not launch Unity, the benchmark program or either engine editor.

## WorldBLD runtime lab

Run **Play Windows → WorldBLD Lab.cmd** to inspect the packaged UE 5.9
runtime. Press **1** for the loop, **2** for CityBLD parcels, **3** for
the swept RoadBLD surface or **Esc** to exit. See the
[runtime results and limitations](Docs/WorldBLD.md) for details.

## Road Lab city growth

1. Open **Cities → Place city**. Pick a household target from 0 to 99,999
   or use **0**, **1k**, **3k** or **5k**. Click a dry site, including one
   along an existing street. The city starts with access and zero households.
   Placement preserves the current speed. A target of zero holds development.
2. Press **G → Developed**, select the city, enter its **Household target**
   (0–99,999) and click **Set target**. Resume time with **Space**. Lowering
   the target keeps all existing homes. Each city stops when it reaches its
   own target. Only the host can place cities or set demand in a shared game.
3. Open **O → Boundaries → Land ownership**. Bright colors group owners
   and gray marks unclaimed land. Zoom within 32 km for individual holdings.
   Clean Start initially gives owners about one in five parcels. New claims,
   transfers and inheritance occur throughout the region, including inside
   city limits. Looking at remote land leaves the save unchanged.

Named boundaries in a new region stay inactive until you place a city.
Cedar Works retains a fixed tutorial neighborhood. Existing saves keep
their residents and targets.

The planner looks for nearby streets, connecting a feeder where needed.
As the simulation runs, it negotiates access and builds streets in several
neighborhoods in parallel. Each neighborhood opens for home construction
only after its streets are complete. Use **O → City growth → Neighborhood
street plans** to follow construction. Rural homes share the city's demand.
City limits expand automatically around approved neighborhoods and city
streets. A county road alone leaves surrounding land rural. Water, steep
ground, neighboring cities and landowner refusals can still constrain growth.

The **O** menu can update layers over the displayed terrain while the camera
stays in the same area. **Planning → Planned properties** shows existing
parcels while unfinished surveys fill in. Survey previews do not advance
the clock or release lots for construction.

## Phase 5 · Towns, farms and local markets

Choose **New world → Presets → Cedar Works → Create world** to start with
a processor, grocery and working neighborhood. Save an existing game before
replacing it. Close the active tool tray to see **Local markets** in the
upper left. The report opens on existing saves too.

![Homes, driveways and yards on a Cedar Works street](Docs/Neighborhood.png)

### Follow a market

**Visit** takes the camera to a business. **Neighborhood**, **Rural home**
and **Farmstead** appear when the corresponding destinations exist. **Esc**
returns to the map without moving the camera.

Businesses in the same numbered area share a connected road network. Each
business shows the area's household count, so count it once per area. The
nearest network appears first. Area numbers can change when you move.

| Monthly figure | How to read it |
| --- | --- |
| Retail sales | Purchases at grocery stores. Processor sales include wholesale and export revenue and appear on their own rows. |
| Payroll and net profit | Totals across all listed employers. Each firm's profit equals sales less wages, inputs and overhead. |
| Local units | Goods bought locally by stores. Both sides show the transfer, but the total counts it once. |
| Imports and exports | Stores import to fill shortfalls. Processors can use an outside contract for capacity left after local sales. |

![Connected stores and an isolated processing campus after a reload](Docs/TradeAreas.png)

Try placing a processing campus on a separate road and check the household
count and exports. Connect the road to the town and reopen the report.
Employers influence site selection and trade. The city’s household target
controls housing demand. Vehicles at the docks are parked scenery. Individual farm deliveries
and freight trips are outside this model.

### Review town growth

Press **G**, choose a developed town and open **City council**. The target
button fits the limits on screen. The council shows population, housing
target and growth constraints. Use the growth overlays and point at a
site to read local planning information.

* **Claim city** lets you review optional land surveys. **Survey new land** requests
  candidate parcels. Click a numbered area or its row to include or exclude
  it. Check the land, potential homes and affected properties before approving.
* **Defer** saves a manual decision for later. Automatic expansion continues.
* **Expand city** lets you draw an adjoining area. Check the preview acreage
  before applying it. A changed city or proposal invalidates an old selection.

![Five parcels selected while South farm remains outside the proposal](Docs/Annexation.png)

### Inspect a farm

Use **Farms** to place a farm beside a suitable road. Open the survey and
select the farmhouse or an individual field to check acreage, operator
and access. The parcels overlay groups holdings by operator. Crop rows,
fences, orchards, barns and equipment become visible as you zoom in.
The buildings are procedural Unreal models fitted to the simulated parcels.

![Farmhouse, equipment and barn beside a field](Docs/Farmstead.png)

### Verify the player

The `-Placement` check founds two empty cities with targets of zero and 31,
toggles three overlays, then advances time to verify growth. The `-Signal`
check changes a target in the directory.
Run the simulation checks from the Unreal folder with

```powershell
dotnet run -c Release --project .\Simulation\Bridge\Tests\CountyBridgeTests.csproj -- --households
dotnet run -c Release --project .\Simulation\Bridge\Tests\CountyBridgeTests.csproj -- --ownership
dotnet run -c Release --project .\Simulation\Bridge\Tests\CountyBridgeTests.csproj -- --cityscale
```

The `-Settlements` gameplay check uses isolated saves. It opens the market
report, visits a neighborhood, renders the businesses, builds a farm and
an isolated campus, reloads the save, claims a town and approves a partial
annexation. It checks the resulting area against the selected parcels.
Look in the run's `Settlements/Saved/CountyTests` folder for ten screenshots.

## Phase 4 · Roads and crossings

Choose **New world → Presets → Granite Narrows → Create world**. This optional
map starts above a lake crossing on a hand-shaped reach of Cedar Coast. Its eight
roads are ordinary simulation roads. Try removing the bridge, editing the banks
or saving a copy. Creating a new world replaces the current session, so save
any work first.

![Granite Narrows in the Windows player](Docs/Narrows.png)

Close the tool trays and click **Next overlook** under the top bar on the left.
The six stops cycle through the lake, bridge deck, west portal, gravel junction,
east portal and western approach. Use **Tab** to hide the interface. Open
**Terrain → View & light** to change the sun angle.

![Steel and concrete highway bridge](Docs/Span.png)

The same renderer runs on player-built and generated roads. Pavement markings,
surface grain, guardrail posts and reflectors follow distances along the route.
Roads crown toward the center and flatten into junctions. At close range the
terrain, Landscape collision and heightmap export share a finer roadbed sampled
from the road survey. The extra detail leaves the saved elevations and drainage
simulation intact. The ground stays beneath the bridge and above the tunnel.

![Lit west tunnel entrance and road cut](Docs/Portal.png)

Bridge supports use surveyed positions and skip conflicting roads. A separate
Chaos collision mesh follows the deck, guardrails, underside and piers. The
same mesh carries the tunnel pavement, walkways and curved vault through both
portals. It blocks vehicle bodies and suspension traces while leaving terrain
tools free to select the land. Collision streams with detailed geometry inside
the local road window, which must be less than 5.2 km across.

![The highway at road level](Docs/BridgeRide.png)

At the lake or bridge deck stop, choose **Inspect bridge** in the upper left.
Choose **Next overlook** twice from the opening view to reach the west portal,
then **Inspect tunnel**. The same controls appear near crossings on other maps.
Close tool trays and zoom to a view width of 2.2 km or less. Inspection follows
the closest visible crossing and returns to the previous camera on exit.

| Control | Road inspection |
|---|---|
| Space | Pause or resume automatic travel |
| W / S | Move forward or back manually |
| Hold Shift | Travel faster |
| Tab | Hide or restore controls |
| Esc | Return to the map |

![Approaching the west portal](Docs/Entrance.png)

The inspection camera rides at eye height. It creates no simulated traffic.
Divided highways have separate bores. The walls follow surveyed elevations,
with recessed fixtures, emergency cabinets, raised walkways and regular
overhead lights. At the openings, a cut mesh replaces only the affected
Landscape proxies. The hillside above remains continuous.

![Inside the Granite Narrows tunnel](Docs/Tunnel.png)

![Paved and gravel roads at the county junction](Docs/Junction.png)

The packaged Unreal material uses generated color and tangent-space normal maps,
with separate roughness values for asphalt (0.74), polished tire paths (0.56)
and gravel (0.94). A fresh cook with CountyPavement can also sample roughness
per pixel from the color texture's alpha channel.

The `-Roads` gameplay test opens the preset menu and captures the six overlooks
and four road-level views. It checks wheel contact and vehicle clearance through
both approaches, tests the open space below the bridge, compares pavement
with and without normal detail, then saves and reloads the county.

## Phase 3 · Signal interface

![Title screen](Docs/Title.png)

The title uses the Unity workshop artwork and the same four choices. **New world**
opens the map designer. **Cedar Coast** opens the classic map. **Load game**
opens the save browser. **Graphics** offers six presets from Very Low to Ultra.
Press **Esc** to quit from the title.

Choose **New world → Presets → Cedar Works → Create world** for a town with housing,
a processor and a grocery on connected roads. Click a business and choose **Details**
to inspect its activity. Open **Roads**, select a street type and mark the endpoints. Raise the city’s
household target and advance time to see development. Click the selected tab again to put
the tool away. Save with **Ctrl + S** before replacing a county.

![Road building in Cedar Works](Docs/Roads.png)

| Where to look | What you can do |
| --- | --- |
| Top bar | Open government and settlement records, pause or change speed. Hover over the population for jobs, towns, farms and roads. |
| Overlays | Combine boundary, road, farm, water and planning layers. Leave City phases open and point at a town for local lot sizes. Local saves store the selected layers. |
| People button | Host a game, join by address or disconnect. |
| Upper-right menu | Create a world, save, load, copy a generated world code, change the view or graphics, open debug tools and quit. |
| Bottom tabs | Select Terrain, Roads, Water, Cities, Farms or Measure. Controls above the tabs change with the current tool. |
| Minimap | Click to travel, expand the map, use + and − to zoom or use the target to return to the starting view. |

![City growth layers and legend](Docs/Overlays.png)

### Choose a starting location

Open **New world**, choose **Coastal**, enter seed `360183` and click **Apply**.
Select **Regional** roads for the network. The eight generated landscapes cover
250 × 250 miles in PCW21. The Landscape and Advanced panels adjust eleven features.
You can also paste a complete PCW code. Cedar Works and Classic are fixed maps.

Use the wheel to zoom and drag to pan. Turn on county lines and sites, then
search for a county or click land to start at the county seat. **Locate starting point**
returns to your selection. **Pin map** keeps a reference while you adjust
the settings. Drag the divider to compare. Select **Create world** and confirm
**Replace world** if a game is already open. You can cancel regional road generation
while it is running. The current game stays in place until the new world is ready.

![Preview and starting location controls](Docs/Setup.png)

**G** or the crest opens the government directory. Follow links from a state to
a county and its settlements. Use the full directory for additional records,
search and camera controls. **L** opens Land survey. Click the ground to pin the
site, then select **Government** for the local authority, county services, area
and population. The colored names open the linked records.

![Government pin with the arterial and widening overlays](Docs/Government.png)

### Generated worlds and Terrain Lab

New six-digit seeds use **PCW21**. For example, `PCW21-RV-360183-50-50-50-50`
opens River Valley at 250 miles per side (402,336 metres). The game uses the
TL8 terrain survey, contour measurements, local relief, drainage, and habitat
calculations for all eight regions. Great Lakes corresponds to Lake district
in Terrain Lab. Archipelago corresponds to Islands.

The setup preview and game share the same generated world when the full code
matches. The game places counties, settlements, roads, and farms on that terrain.
The overview widens thin channels so they remain visible. Ground queries for
construction and water simulation use the physical riverbanks.

In PCW21 worlds the natural view uses Terrain Lab's `M_Land` and `M_LabWater`
materials and its tree, rock and ground cover meshes. The simulation samples
TL8 habitats and places plants at stable world coordinates, leaving room for
roads, settlements, farms and water. Near-bank moisture uses metres above
the local water level. Existing PCW21 worlds may show different vegetation
and wetland coverage after this change.

The five 4K ground sets in `Content/Lab` use [Poly Haven](https://polyhaven.com/)
scans released under [CC0](https://polyhaven.com/license). The source sets are
`grass_ground`, `forrest_ground_01`, `gravelly_sand`, `rock_face` and `snow_02`.

Full PCW1–20 codes and existing saves keep their original generator and extent.
The fixed Cedar Works, Classic, Alpine Pass, and Granite Narrows scenarios keep
their original settings. The standalone Terrain Lab stays a separate executable
with its own test worlds and editing tools. Use a PCW code to share a game
world. Standalone TL8 files, brush strokes, and test scenes are independent.

## Phase 2 terrain and streaming

In Cedar Works, zoom out to about 2.7 km and orbit toward the horizon to
see the surrounding woodland. Zoom back in on the main street to inspect
curbs, lane markings, separate sidewalks and pedestrian crossings. Tree
crowns and branches gain detail as the camera moves closer.

![Cedar Works at a 2.7 km span](Docs/CedarVista.png)

Save your current game first. Choose **New world → Presets → Alpine Pass → Create world** for
a playable mountain county in morning light. It opens above a river between
two ridges. The starting 10 km square ranges from about 1,552 to 4,420 m.
Use **Terrain → View & light → Next overlook** to visit a river valley,
high lakes and a bend in the river. The next click returns to the pass.
Each stop moves the camera within the same world. **Home** fits the entire
region. The minimap target returns to the start. **Tab** hides the interface.

![Morning in Alpine Pass](Docs/Highlands.png)

Open **Terrain → View & light** on any map. **World Partition** shows
the number of loaded cells and the width of the current terrain window.
Use the minimap to travel across the county. Zoom in to see finer ground.
Roads and brush strokes update the native Landscape, including collision.
Saves keep your actual camera position, zoom and edits.

Unreal streams up to 16 cells containing 64 Landscape components. The
simulation supplies fresh heights as the camera moves. A window can cover
the entire generated map at overview scale or a small part of town.
Panning by a short distance reuses the same samples. At the first Alpine
overlook the original 10 km reference grid stays in use until the view
leaves its bounds or zooms below 1 km.

![Terrain at High Lakes on a streamed window](Docs/HighLakes.png)

The editable mesh fills the distance and any cells still loading. Survey
overlays use it to display their colors. Clear the overlay to see native
ground again. **Use editable terrain** and **Use native Landscape** let
you switch surfaces manually without changing the simulation.

Day, Morning and Dusk change sunlight, shadows and haze without advancing
the simulation. All native windows share a 505 × 505 vertex grid.
PCW21 keeps the Lab materials at regional zoom and samples the full native
grid for windows at least 8,192 metres wide. Beyond the window it samples
64 bands with 96 segments per side, clipped at the map boundary. Distant
forests use simplified crowns and ground shading.

For fixed scenarios and earlier generators, Light
and High subdivide the sampled triangles to fit that grid. Ultra samples
every vertex, as does the original Alpine reference view.

| Detail | Mesh texture | Native source samples | Editable mesh samples |
| --- | --- | --- | --- |
| Light | 1024 × 1024 | 169 × 169 | 129 × 129 |
| High (default) | 2048 × 2048 | 169 × 169 | 129 × 129 |
| Ultra | 2048 × 2048 | 505 × 505 | 257 × 257 |

![Town streets and woodland in Cedar Works](Docs/Street.png)

The ground blends meadow, soil, beach, rock and snow with slope and altitude.
Forests thin with height. Distant terrain uses 32 increasingly wide bands
of surrounding elevation and water samples. At coarse scales narrow waterways
and fine tree cover can disappear. Zoom in for parcel work. Analysis layers
keep their original colors. The natural ground textures give way to the
regional color map above a 65 km span.

To inspect terrain in Unreal Editor, see [Landscape export and import](Docs/LandscapeImport.md).
Custom inspection maps stay separate from the playable Alpine Pass map.
Changes made in Unreal Editor do not write back to saves.

| Action | Input |
| --- | --- |
| Pan and orbit | WASD or middle drag to pan. Right drag horizontally to rotate and vertically to look from straight down through the horizon to 89° up. Q and E rotate. Shift speeds up movement. |
| Change scale | The wheel and + and − buttons zoom continuously at your chosen angle. Ctrl + click focuses on a location. Home or End fits the whole region overhead with north at the top. |
| Build roads | R, then select endpoints. Hold left Shift to continue. Custom bends use three points. |
| Inspect and measure | O opens Overlays, L opens land suitability and G opens the directory. M measures distance. Shift + M measures area. |
| Shape land | Choose a terrain tool, adjust the radius with [ and ], then hold the left button. Shift reverses raising and lowering. Ctrl + Z and Ctrl + Y undo and redo. |
| Road structures | Select a bridge or tunnel and adjust height or depth with Page Up and Page Down. |
| Workshop | F8 toggles Blocks. F7 opens replay and files. Shift + F9 opens report options. F9 captures a report. F10 takes a pair of screenshots. |
| Change time | Space to pause or resume, keys 1–4 for 1×, 3×, 5× and 10× |
| Manage a game | F5 to quicksave, Ctrl + S to save, Ctrl + L to load, Tab to hide controls, Esc to cancel or open the menu |

**Council** manages optional land surveys and annexation. Approve switches to the county overlay.
Select the parcel colors to accept, then click inside the town. An empty selection
approves all parcels. **Blocks** previews lot layouts without changing the road network.
**Farms** creates farms and toggles automatic growth. **Manage together** takes
two farm selections followed by confirmation. **Separate** returns a farm to
independent operation. Pin a field and choose **Divide into a new farm** to review a split.
The **people** button supports direct connections on a trusted LAN. Save before joining.
Guests return to their local county on disconnect. Only the host can save a shared
county or change simulation speed.

### Survey land and plan streets

Press **L** or choose **Overlays → Terrain → Land survey**. Hover for a reading
and click to pin a location. Compare six land uses. **Area** considers the surroundings,
**Site** considers the spot, and **Blend** combines 65% area with 35% site.
Toggle the heatmap to inspect the terrain under the pin. Under **Overlays → City growth**,
combine demand, neighborhoods, subdivisions, street plans, arterial routes and
**Traffic and widening**. Point at roads for trips and capacity. Light strips
show land already purchased for widening. Dashed lines indicate planned routes.

**Measure** shows distance, bearing, rise and grade or rectangular area. Drag across
the map or select two endpoints. The area readout includes east–west and north–south
distances, square feet, acreage and perimeter. Use **Clear** or Esc to remove it.

![Area and side measurements](Docs/Survey.png)

Under **Terrain → Flatten**, choose **Sample** and click the
ground to lock a target elevation, or enter a height. The strength slider
affects sculpting. **Water → Add water** pours at the chosen flow rate while
you hold the mouse button and the simulation is running.

### Compare lots

Press **F8** and click inside a closed road block. Single-player time pauses
until you leave. Edit the lot rules, switch off unwanted frontage in **Roads**
and review access, overlap and shape under **Checks**. **Pin as A** retains a
layout on this block. Edit B and switch between A and B to compare. This tool
previews lots without transferring ownership or constructing homes.

![Block Lab lot comparison](Docs/BlockLab.png)

**Files** saves named JSON presets and exports reports with the selected block's
roads, lots, homes and validation results. Choose **Slots** for four starting
layouts and eight numbered presets. Use the clipboard controls to exchange
version 1 settings with Unity Block Lab. Road exclusions apply only on the matching
block. Files live under <code>%LOCALAPPDATA%\Mil Caminos\Unreal\Saved\BlockLab</code>.

### Replay and capture

In an offline county press **F7**, then **Record**. Play normally and return
to the same panel to stop or review. The recorder holds the most recent 180 simulation
views, subject to a 48 MiB estimated memory budget. Use the arrow keys or
the controls to step through them. Edits are disabled during review. Esc
returns to the live county, paused. Press Space to resume. Starting a new
recording, loading or creating a county, connecting or quitting clears history.

**F10** creates a side-by-side image with and without controls. **F9** captures
a local ZIP with both views, camera and map metadata, a town summary and frame
timings. **Shift + F9** lets you add a note and opt into **Include current map
snapshot** before choosing **Save report**. The **F7** panel's **Open reports
folder** button opens the local reports under
<code>%LOCALAPPDATA%\Mil Caminos\Unreal\Saved\Counties\Reports</code>. Review
any visible names, notes and save data before sharing a report.

Use <code>Play Windows\Check Multiplayer.cmd</code> to check the installed
simulation with a second PC or a local guest. See the
[multiplayer instructions](Simulation/Multiplayer/README.md).

### Navigate the world

Click the minimap to jump to another location, or use **Expand** for a larger
view. The marker shows the current camera area. The base map comes from the
generated terrain and coastline. The road overlay refreshes as the network
changes. Fine brush edits are visible in the game view only.

![Expanded map and regional roads](Docs/Navigation.png)

## Open an existing Unity county

1. Save the current game. Open **Load game** and choose **Show Unity originals**.
   This opt-in list reads the original save folder for the current Windows user.
   Select an entry labeled **Classic**. The game asks before replacing the active county.
2. The saved simulation speed is restored. Press Space to pause if you need to
   inspect the county. Press **Ctrl + S**, enter a new name and choose **New save**.
   The Unity original stays read-only.
3. Replacing a named Unreal save requires confirmation. The prior version is
   available as **Previous copy** under **Load game**. A multiplayer host can
   load a replacement county for everyone after confirming the change.

If the Unity file is on another PC, use **Open import folder**, copy the
complete `.county` there and select **Refresh**. These entries are labeled **Unity**.
Use Unity Classic for unseeded maps and other unsupported saves. Keep the originals.

| Source | Supported saves |
| --- | --- |
| City Roads 1.2.1 and the One World Trade Center build | Complete seeded v10 PCW maps with matching format 3 build IDs |
| Older format 2 without build identifiers | Complete seeded v10 PCW6 maps |

The compatibility tests compare the map, roads, households, farms, jobs, terrain
edits and water after import and re-save. Water levels can vary by fractions of a
millimetre when regenerating the simulation. Unknown releases or damaged saves
should fail without replacing the active game.

- Unity originals live under `%USERPROFILE%\AppData\LocalLow\Project County\Project County Terrain Workshop\SaveGames`.
- Unreal saves live under `%LOCALAPPDATA%\Mil Caminos\Unreal\Saved\Counties\SaveGames`.
- The Windows player extracts about 623 MiB under `%LOCALAPPDATA%\Mil Caminos\Players\<package id>`.
  Keep the compressed package together with its matching executable.

## Conversion status

The Windows player uses the native ProjectCounty Windows cook and a lit
`/Game/CountySurface` material. For natural terrain and trees the player
looks for the cooked engine material instance in `BasicShapes` with a
`BaseColorTexture` input. A cook without that instance falls back to vertex
colors. The terrain check requires the textured path. The entry map, shader archives, asset registry,
simulation and runtime ship together. This build is independent of the comparison lab.

Classic terrain noise, procedural buildings, vegetation, lighting and road structures
still differ from Unity. Imported Unity camera angles and distance convert to
Unreal yaw and tile span. The [city replay tests](Simulation/CityReplay/README.md)
reproduce the original Groveton road 801 and Franklinville factory location.
The survey now preserves Unity's intermediate precision when scoring settlements.
New maps and Unity imports use the corrected scoring. Previous Unreal saves
retain their original survey when reloaded, saved again or joined by a guest.
Keep the save to share that layout. Starting again with its code uses the new
survey. Hosts and guests must use matching updated Unreal players.

Two separate processes have exchanged a complete region, edits and time updates
on one PC. Two physical PCs, network latency and mixed Unity and Unreal sessions
remain unverified. Keep Unity Classic available for unsupported saves and comparisons.

## Architecture

- `Source/ProjectCounty` contains the C++ game mode, camera, HUD, picking,
  procedural geometry, view cache and simulation connection. A player controller
  maps the camera target to a 2D streaming source in the cooked grid. Each
  proxy receives matching transient height and normal textures and a new
  Chaos heightfield. The renderer retires the corresponding procedural
  triangles once the whole proxy is ready. Outside the active
  cells, the terrain grid and distant bands fill in the view. World Partition
  streams Landscape actors. Roads, water, trees, and simulation data still
  come from the live model.
- `Simulation/Core` compiles the shared road, water, terrain, town, property, farm,
  economy, networking and persistence code from `Assets/Runtime` against .NET 10.
  The portable services and math code supply the calls that previously depended on
  Unity. Keep the shared source and data folders when building from source.
- `Simulation/Bridge` translates player commands into model operations and returns
  camera-relative samples and scene objects. `Simulation/Host` runs the model in
  a separate local process. The Unreal client exchanges commands and binary scene
  snapshots through a private session directory. The existing simulation owns game
  state. It has not been rewritten for MassEntity.
- `BuildTools/Preview.cs` verifies the package, extracts the versioned runtime,
  launches the player and waits for exit. The repository updater supports Unity,
  dual-engine and Unreal-only packages.

## Rebuild and test on Windows

Install the licensed [WorldBLD plugins](Docs/WorldBLD.md#reproduce) locally
before the first build. A player using the Windows package needs no editor.

Project County targets Unreal 5.9.0. The Windows build was verified with the
MSVC 14.50.35739 x64 compiler, Windows SDK 10.0.26100.0 and x64 .NET 10 SDK.
Use the Visual Studio 14.50 toolset component if Unreal rejects MSVC 14.51.
For an isolated toolchain, the build also recognizes an Unreal AutoSDK under
`Local\Toolchains` when `UE_SDKS_ROOT` is unset.
See the [benchmark and test instructions](Docs/EngineComparison.md).
These commands run in PowerShell from the `Unreal` directory.

The Windows simulation target compiles the [TL8 sampler](Simulation/TerrainLab)
into `CountyTerrainLab.dll` alongside CountyHost. It reads the Perlin table
from the selected Unreal engine source installation. Set `UE_ROOT` for a
standalone simulation build if the engine lives outside the default folder.
The host computes the PCG spatial noise input without starting an editor or
an instance of Terrain Lab. The game ships the sampler with the simulation.
Keep the TL8 source snapshot versioned with PCW21 so experiments in the
standalone project cannot change existing worlds.

```powershell
$UE = 'E:\Unreal Engine\UE_5.9'
.\Build.ps1 -UE $UE -Step All
```

The optional all-region check compares independent surveys, setup previews,
and playable points. It regenerates several full worlds and can take time.

```powershell
dotnet run -c Release --project .\Simulation\Bridge\Tests\CountyBridgeTests.csproj -- --tl8
```

The build compiles the editor and game, cooks the Windows content, publishes
the simulation, and stages files under the project using the Shipping receipt.
It checks for the map, material, registry and shader archives even if the editor
returns exit code zero. It tests the stage, then extracts and launches the
versioned package with its bundled .NET runtime. Look for **Verified player**
under `Artifacts\Shipping\Run-*`. Keep `MilCaminos.exe` and `UnrealPlayer` together.
The script leaves the installed game and repository's published files untouched.

For separate steps, run `Build.ps1 -Step Editor` and `Build.ps1 -Step Game`.
Double-click **Build Native Landscape.cmd** in a Windows session where Unreal
Editor can start. To use a different engine folder, set `UE_ROOT` first.
The script builds the editor module, checks the height source, reuses or creates
Alpine Pass and cooks the map with its streaming cells. It leaves the player
package alone. Then `Build.ps1 -Step Stage` uses the newest successful
partition cook, or an explicit `-NativeCook` path. The stage uses Alpine Pass
as its persistent world and streams Cedar Works on startup.
**Cook Native Content.cmd** remains the Entry-only diagnostic path.

The optional `Archive` step invokes UAT for a conventional .pak archive. It requires
a writable engine intermediate directory and a locally installed .NET 10 runtime.
The optional `Preview` step uses the lab's cooked engine assets for diagnostics.
Only the native build checks for the game's own material.

### Verification

```powershell
dotnet run --project .\Simulation\Bridge\Tests\CountyBridgeTests.csproj -c Release -- --landscapes --loopback
dotnet run --project .\Simulation\NativeLandscape -c Release -- --test-partition
dotnet run --project .\Simulation\Multiplayer -c Release -- .\Local\Simulation\CountyHost.exe --regional
dotnet run --project .\Simulation\CityReplay -c Release -- -all
..\Launcher\Tests\run.ps1
```

For a compatibility check, supply one or more complete Unity archive paths to
`dotnet run --project .\Simulation\Compatibility -c Release --`. Add `--classic`
after the separator to exercise opt-in discovery for originals in the Unity folder.
Do not commit player data or local test output.

```powershell
$scratch = Join-Path $env:TEMP ('CountyCheck-' + [Guid]::NewGuid().ToString('N'))
$game = Start-Process -FilePath '..\Play Windows\MilCaminos.exe' -ArgumentList @('--test', ('"{0}"' -f $scratch)) -WindowStyle Hidden -PassThru -Wait
if ($game.ExitCode -ne 0) { throw "Package test failed. See $scratch\test.log" }
Get-Content "$scratch\test.log"
$player = Get-ChildItem "$scratch\Players" -Directory | Select-Object -First 1
.\BuildTools\Test-CountyGameplay.ps1 -PlayerRoot $player.FullName -Roads -Signal -Workshop -Terrain -Partition -Settlements
.\BuildTools\Test-CountyGameplay.ps1 -PlayerRoot $player.FullName -SkipTour -LabViews
```

The Lab views check opens Coastal seed 730521 and then Mountains seed
360183 through game setup. It checks the active Lab scenery, wheel zoom,
whole-map framing, terrain picking, and level and upward views. The eleven
captures are under the test run's `LabViews/Saved/CountyTests` directory.

The package test verifies all player files and the loaded material, renders
Cedar Works with Direct3D 12, edits a road and the terrain, advances time and
restores a save. The gameplay test captures the regional map and exercises
click-to-travel. Add `-UnitySave` with a list of .county paths to render each
import, save and reload it in an isolated game directory, compare counts and
verify the original files are unchanged. The workshop check tests lot presets,
land and government views, area measurements, replay, a ZIP with an optional
save and the two different sides of the comparison image.

The Signal check renders the title, dashboard, all six trays, overlays, saves,
directory, government, city details, multiplayer, graphics, report options, menu
and setup. It checks the packaged artwork, visible title text,
road preview, save metadata, reloaded overlay selection and initial map preview.
It also sends clicks to the workshop menu, New world and all six tabs, then
checks that a second click on Measure releases the tool.

The terrain check runs in a separate scratch county. It checks all three
detail levels, captures the light presets and four mountain views, exports
a 505 × 505 heightmap, verifies its scale and elevations, and switches from
the slope overlay back to textured terrain. Add `-SkipTour` to skip the
regional tour while iterating on those views.

The partition check uses a cooked native map. It verifies streaming across
the pass, a brush edit and reload, High Lakes, all four world corners,
the full world, and a new road in Cedar Works. Inspect
`Partition\Saved\CountyTests\cells.txt` for the 64-bit component masks and
`elevations.txt` for the live terrain height and the hit on the native
collision surface in metres.

For a camera comparison, pass <code>-UnityCapture</code> with a Unity debug ZIP
from the world code of the **first** supplied Unity save. The test extracts
the reference screenshot, reads its camera and captures the corresponding
Unreal view with and without the arterial overlay. Look under
<code>Local\Gameplay\Run-*\Import-1\Saved\CountyTests</code> for
<code>Unity.png</code>, <code>Reference.png</code> and <code>Arterials.png</code>.
An earlier capture may show less growth than a later save of the same map.
