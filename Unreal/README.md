# Mil Caminos on Unreal Engine 5.7

This Windows preview opens the working county simulation in an Unreal game window.
Start `Play Windows\MilCaminos.exe` in the repository. The neighboring `UnrealPlayer`
folder holds the package and its manifest. The preview includes its own .NET runtime.
It does not launch Unity, the benchmark program or either engine editor.

![Cedar Works in the Windows player](Docs/CedarWorks.png)

## First county

Cedar Works opens with housing, a processor and a grocery on connected roads. Select
**Survey** and click a business to inspect its activity. Extend a street in **Roads**,
place a processor near connected frontage in **Cities**, and advance time to watch
household demand change. Use **Saves → Save as** before replacing the county.

For a larger test choose **New map → Coastal**. Enter seed `360183`, enable
**Road network** and select **Create county**. Wait for generation to finish.
The eight generated landscapes cover 500 × 500 miles. **Land settings** adjusts
eleven features. A complete PCW world code overrides the individual controls.
Cedar Works and Classic are fixed maps.

## Phase 2 terrain preview

In Cedar Works, zoom out to about 2.7 km and orbit toward the horizon to
see the surrounding woodland. Zoom back in on the main street to inspect
curbs, lane markings, separate sidewalks and pedestrian crossings. Tree
crowns and branches gain detail as the camera moves closer.

![Cedar Works at a 2.7 km span](Docs/CedarVista.png)

Save your current game first. Choose **New map → Alpine pass → Continue** for
a playable mountain county in morning light. It opens above a river between
two ridges. The starting 10 km square ranges from about 1,552 to 4,420 m.
Use **Terrain → View & light → Next overlook** to visit a river valley,
high lakes and a bend in the river. The next click returns to the pass.
Each stop moves the camera within the same world. **Home** takes you to the
original starting valley. **Tab** hides the interface.

![Morning in Alpine Pass](Docs/Highlands.png)

**Terrain → View & light** works on existing counties too. Day, Morning and
Dusk change sunlight, shadows and haze without advancing the simulation.
The detail controls affect the player view. Your edits and save data keep
the same physical scale.

| Detail | Ground image | Terrain grid | Best use |
| --- | --- | --- | --- |
| Light | 1024 × 1024 | 129 × 129 | Moving around quickly |
| High (default) | 2048 × 2048 | 129 × 129 | Towns and ordinary play |
| Ultra | 2048 × 2048 | 257 × 257 | Examining slopes, riverbanks and grading |

![Town streets and woodland in Cedar Works](Docs/Street.png)

The ground blends meadow, soil, beach, rock and snow with slope and altitude.
Forests thin with height. Distant terrain uses 32 increasingly wide bands
of surrounding elevation and water samples. At coarse scales narrow waterways
and fine tree cover can disappear. Zoom in for parcel work. Analysis layers
keep their original colors. The natural ground textures give way to the
regional color map above a 65 km span.

To inspect terrain in Unreal Editor, see [Landscape export and import](Docs/LandscapeImport.md).
The live simulation still drives editable procedural meshes. Native Landscape
inspection maps are separate from live games. There is no World Partition
streaming or synchronization of editor changes back to saves in this preview.

| Action | Input |
| --- | --- |
| Pan and orbit | WASD or Shift + middle drag to pan. Middle drag to orbit. Q and E rotate. |
| Change scale | Wheel to zoom, Ctrl + click to focus, End for the full map, Home for the starting view |
| Build roads | R, then select endpoints. Hold left Shift to continue. Custom bends use three points. |
| Inspect and measure | O opens Survey, L opens land suitability and G opens government. M measures distance. Shift + M measures area. |
| Shape land | Choose a terrain tool, adjust the radius with [ and ], then hold the left button. Shift reverses raising and lowering. Ctrl + Z and Ctrl + Y undo and redo. |
| Road structures | Select a bridge or tunnel and adjust height or depth with Page Up and Page Down. |
| Workshop | F8 toggles Blocks. F7 or Shift + F9 opens Tools. F10 takes a pair of screenshots. |
| Change time | Space to pause or resume, keys 1–4 for 1×, 3×, 5× and 10× |
| Manage a game | F5 to quicksave, F9 to confirm quickload, Tab to hide controls, Esc for exit options |

**Council** manages expansion and annexation. Approve switches to the county overlay.
Select the parcel colors to accept, then click inside the town. An empty selection
approves all parcels. **Blocks** previews lot layouts without changing the road network.
**Farms** creates and divides fields, assigns operators and toggles automatic growth.
**Network** supports direct connections on a trusted LAN. Save before joining.
Guests return to their local county on disconnect. Only the host can save a shared
county or change simulation speed.

### Survey land and plan streets

Choose **Survey** and mark a point on the map. The **Use** tab compares six
land uses. **Area** considers the surroundings, **Site** considers the spot, and
**Blend** combines 65% area with 35% site. The preview interpolates a grid of
samples. Click the location to get a direct model reading. **Gov** shows the
responsible authorities and totals. **Growth** shows demand, neighborhoods,
subdivisions, street plans, arterial routes and future widening. Select one layer
at a time. The arterial layer uses dashed lines for planned routes.

**Land** includes distance, bearing, grade and rectangular area. Drag across the
map or select two endpoints. Right-click to clear the measurement. Choose
**More layers** for roads, structures, farm parcels, city phases, water depth
and shoreline. Under **Terrain**, choose **Sample flatten height** and click
the ground once to lock a target elevation. The strength slider affects
sculpting. Water pours still add 10,000 cubic metres.

### Compare lots

Open **Blocks** and click inside a closed road block. Single-player time pauses
until you leave. Edit the lot rules, switch off unwanted frontage in **Roads**
and review access, overlap and shape under **Checks**. **Pin A** retains a
layout on this block. Edit B and switch between A and B to compare. This tool
previews lots without transferring ownership or constructing homes.

![Block Lab lot comparison](Docs/BlockLab.png)

**Files** has four starting layouts and eight personal slots. Use **Copy JSON**
and **Paste JSON** to exchange version 1 settings with Unity Block Lab. Road
exclusions are specific to the original block and do not transfer. The numbered
presets live under <code>%LOCALAPPDATA%\Mil Caminos\Unreal\Saved\BlockLab</code>.

### Replay and capture

In an offline county choose **Tools**, then **Record**. Play normally and return
to **Tools** to stop or review. The recorder holds the most recent 180 simulation
views, subject to a 48 MiB estimated memory budget. Use the arrow keys or
the controls to step through them. Edits are disabled during review. Esc
returns to the live county, paused. Press Space to resume. Starting a new
recording, loading or creating a county, connecting or quitting clears history.

**F10** creates a side-by-side image with and without controls. **Capture ZIP**
includes both views, camera and map metadata, a town summary, frame timings
and your optional note. A game save is included only if you turn on **Include
save**. **Open reports folder** opens the local reports under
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

1. Save the current game. Open **Saves** and choose **Show / hide Unity saves**.
   This opt-in list reads the original save folder for the current Windows user.
   Select an entry labeled **Classic**. The game asks before replacing the active county.
2. After loading, the game is paused. Review the county. Use **Saves**, enter a new
   name, then choose **Save as**. The Unity original stays read-only. Replacing a
   named Unreal save requires confirmation.
3. Press Space to resume. Old Unity interface preferences and speed settings do
   not transfer.

If the Unity file is on another PC, use **Open Unity import folder**, copy the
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
- The Windows player extracts about 619 MiB under `%LOCALAPPDATA%\Mil Caminos\Players\<package id>`.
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
Unreal yaw and tile span. Current world generation can produce a different road
number or frontage at a historical coordinate. The [city replay tests](Simulation/CityReplay/README.md)
describe the two known differences and preserve the original strict checks.
Two separate processes have exchanged a complete region, edits and time updates
on one PC. Two physical PCs, network latency and mixed Unity and Unreal sessions
remain unverified. Keep Unity Classic available for unsupported saves and comparisons.

## Architecture

- `Source/ProjectCounty` contains the C++ game mode, camera, HUD, picking,
  procedural geometry, view cache and simulation connection. Unreal rebuilds visible
  terrain from the current editable map window. It does not depend on World Partition.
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

Use Visual Studio C++ tools, the Windows SDK, Unreal 5.7 and the x64 .NET 10 SDK.
These commands run in PowerShell from the `Unreal` directory.

```powershell
$UE = 'E:\Unreal Engine\UE_5.7'
.\Build.ps1 -UE $UE -Step All
```

The build compiles the editor and game, cooks the Windows content, publishes
the simulation, and stages files under the project using the Shipping receipt.
It checks for the map, material, registry and shader archives even if the editor
returns exit code zero. It tests the stage, then extracts and launches the
versioned package with its bundled .NET runtime. Look for **Verified player**
under `Artifacts\Shipping\Run-*`. Keep `MilCaminos.exe` and `UnrealPlayer` together.
The script leaves the installed game and repository's published files untouched.

For separate steps, run `Build.ps1 -Step Editor` and `Build.ps1 -Step Game`.
Double-click **Cook Native Content.cmd** in a Windows session where Unreal Editor
can start normally. To use a different engine folder, set `UE_ROOT` first.
After a successful cook, `Build.ps1 -Step Stage` takes the newest complete
`Local\NativeCook\Run-*\Windows` folder, or an explicit `-NativeCook` path.
It performs both launch tests without writing to the engine installation.

The optional `Archive` step invokes UAT for a conventional .pak archive. It requires
a writable engine intermediate directory and a locally installed .NET 10 runtime.
The optional `Preview` step uses the lab's cooked engine assets for diagnostics.
Only the native build checks for the game's own material.

### Verification

```powershell
dotnet run --project .\Simulation\Bridge\Tests\CountyBridgeTests.csproj -c Release -- --landscapes --loopback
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
.\BuildTools\Test-CountyGameplay.ps1 -PlayerRoot $player.FullName -Workshop -Terrain
```

The package test verifies all player files and the loaded material, renders
Cedar Works with Direct3D 12, edits a road and the terrain, advances time and
restores a save. The gameplay test captures the regional map and exercises
click-to-travel. Add `-UnitySave` with a list of .county paths to render each
import, save and reload it in an isolated game directory, compare counts and
verify the original files are unchanged. The workshop check tests lot presets,
land and government views, area measurements, replay, a ZIP with an optional
save and the two different sides of the comparison image.

The terrain check runs in a separate scratch county. It checks all three
detail levels, captures the light presets and four mountain views, exports
a 505 × 505 heightmap, verifies its scale and elevations, and switches from
the slope overlay back to textured terrain. Add `-SkipTour` to skip the
regional tour while iterating on those views.

For a camera comparison, pass <code>-UnityCapture</code> with a Unity debug ZIP
from the world code of the **first** supplied Unity save. The test extracts
the reference screenshot, reads its camera and captures the corresponding
Unreal view with and without the arterial overlay. Look under
<code>Local\Gameplay\Run-*\Import-1\Saved\CountyTests</code> for
<code>Unity.png</code>, <code>Reference.png</code> and <code>Arterials.png</code>.
An earlier capture may show less growth than a later save of the same map.
