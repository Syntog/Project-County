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

| Action | Input |
| --- | --- |
| Pan and orbit | WASD or Shift + middle drag to pan. Middle drag to orbit. Q and E rotate. |
| Change scale | Wheel to zoom, Ctrl + click to focus, End for the full map, Home for the starting view |
| Build roads | R, then select endpoints. Hold left Shift to continue. Custom bends use three points. |
| Inspect and measure | Right click to cancel and inspect, M to measure between two points |
| Shape land | Choose a terrain tool, adjust the radius with [ and ], then hold the left button |
| Change time | Space to pause or resume, keys 1–4 for 1×, 3×, 5× and 10× |
| Manage a game | F5 to quicksave, F9 to confirm quickload, Tab to hide controls, Esc for exit options |

**Council** manages expansion and annexation. Approve switches to the county overlay.
Select the parcel colors to accept, then click inside the town. An empty selection
approves all parcels. **Blocks** previews lot layouts without changing the road network.
**Farms** creates and divides fields, assigns operators and toggles automatic growth.
**Network** supports direct connections on a trusted LAN. Save before joining.
Guests return to their local county on disconnect. Only the host can save a shared county.

## Saves and installation

- The preview unpacks about 621 MiB under `%LOCALAPPDATA%\Mil Caminos\Players\<package id>`.
  Keep the original package files with the bootstrap. A missing or changed part can
  prevent installation. The downloaded package and extracted cache use separate space.
- Preview saves live under `%LOCALAPPDATA%\Mil Caminos\Unreal\Saved\Counties\SaveGames`.
  Save games are independent of the versioned player files.
- To try a Unity save, use **Saves → Open Unity import folder**. Copy a complete
  `.county` file there, select **Refresh**, and open the entry prefixed with
  **Unity**. Use **Save as** with a new name. The import path never writes to the source.
- Only complete, seeded PCW saves from Unity build `e3e535d7f92642aa9b5f9e59d8e58f32`
  are eligible. The importer checks archive structure, build, terrain generator, map and
  water integrity. Tests used generated fixtures. Keep original saves and use Unity Classic
  for unseeded maps, other versions or any county that fails validation.

## Conversion status

The Win64 Shipping executable, development editor module and simulation compile.
The packaged preview uses the same UE 5.7 engine content and shared shader data
already cooked for the playable comparison. Its game code, starting county and
simulation come from this repository. The package runs independently of the lab.

A fresh production cook is **still pending**. The editor commandlet did not produce
`CountySurface.uasset` in the build environment, and the staging tool could not
write its configuration below the engine installation. The preview uses the built-in
material palette. The procedural buildings, vegetation, road structures and lighting
differ from Unity. Classic terrain noise can also differ. The Unity minimap, detailed
debug and replay tools, specialist workshop panels and full asset set have no exact
equivalents in this preview.

The released Unity build remains available until a clean cook, input and visual
comparison, real player save migration and separate-machine multiplayer checks pass.
The lab's MassEntity and rendering measurements do not measure this game's performance.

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
Run the following from the `Unreal` directory in PowerShell. Adjust the engine path
for the workstation. The normal build needs an editor that can run commandlets
and write the engine staging configuration.

```powershell
$UE = 'E:\Unreal Engine\UE_5.7'
.\Build.ps1 -UE $UE -Step All
```

The build compiles both targets, creates the lit vertex material, cooks the
entry map, publishes the model and stages it beside the game. Native builds
go to `Artifacts\Shipping\Windows` and expect a local .NET 10 runtime.
Confirm the generated material loads, test the native player and check the
packaged dependencies before distributing a production build.

For the tested preview path, the build machine needs the matching Playable
lab's existing Windows engine cook. The script checks both build versions.

```powershell
.\Build.ps1 -UE $UE -Step Game
.\Build.ps1 -UE $UE -Step Simulation
.\BuildTools\Test-CountyDiagnostic.ps1 -UE $UE -KeepStage
```

Supply the newly printed run folder, ending in `Windows` instead of `User`,
as `-Stage` to `BuildTools\Make-Preview.ps1`. Use a new directory for
`-Output`. Copy the resulting executable and its matching `UnrealPlayer`
directory together. Never mix package versions. Test against a new, empty
scratch folder before replacing the published package.

```powershell
dotnet run --project .\Simulation\Bridge\Tests\CountyBridgeTests.csproj -c Release -- --landscapes --loopback
..\Launcher\Tests\run.ps1
$scratch = Join-Path $env:TEMP ('CountyCheck-' + [Guid]::NewGuid().ToString('N'))
$game = Start-Process -FilePath '..\Play Windows\MilCaminos.exe' -ArgumentList @('--test', ('"{0}"' -f $scratch)) -WindowStyle Hidden -PassThru -Wait
if ($game.ExitCode -ne 0) { throw "Package test failed. See $scratch\test.log" }
Get-Content "$scratch\test.log"
```

The package test verifies the installed files, renders Cedar Works offscreen
using Direct3D 12, places a road, raises terrain, advances the clock, writes
and restores a county, and checks the capture and save archive. It uses
`TestCounties` in the scratch directory. The Shipping binary also supports
`-CountyTour` with a separate `-UserDir` for rendered landscape and regional checks.
