# WorldBLD runtime lab

Run **Play Windows → WorldBLD Lab.cmd** or launch `MilCaminos.exe --worldbld`.
Normal play still starts in Alpine Pass. The lab opens a separate level and game
mode without starting the county simulation or opening a county save. It uses
the same Win64 Shipping binary and content as the game. Press **Esc** to exit.

| Key | View | What generates the display |
| --- | --- | --- |
| 1 | Service loop | WorldBLD triangulates the asphalt around an island and samples 32 marking positions. Unreal renders the triangles and instances. |
| 2 | Parcels | CityBLD subdivides a 100 × 80 m block. WorldBLD triangulates the lot boundaries, inset slightly for clarity. |
| 3 | Road | RoadBLD makes a two-lane road, extends it from 24 to 36 m and sweeps a 7 m profile along the resulting centerline. The game renders that surface and adds the paint. |

After 3.5 seconds, check the HUD and
`%LOCALAPPDATA%\Mil Caminos\Unreal\Saved\CountyTests\WorldBLD.json`.
The JSON contains raw parcel coordinates in centimetres, measurements and
module load status. The report is overwritten only when running the lab.

## What worked in UE 5.9.0 Win64 Shipping

| Installed kit | Observed result |
| --- | --- |
| WorldBLD 1.5.0 | Spawned a prefab with its kit component. Recentered a spline without moving its points, found a line intersection, and triangulated 310.37 m² of asphalt in 187 triangles. |
| RoadBLD 1.8.9 | Created the network, edited the road and sampled its centerline. The explicit sweep returned 36 triangles covering 252 m². A visibility trace hit the game's procedural collision on those triangles. |
| CityBLD 1.5.8 | Returned 18 valid polygons, all rendered. Accepted a floor plate and shell and calculated two floor heights for the American low-rise style. |
| CrowdBLD 0.1.7 | Built a zone along the RoadBLD road. An inside and outside point passed the containment test. Verified a vehicle speed setting of 35 and a pedestrian density multiplier of 0.5. Switching to Density mode explicitly was necessary for pedestrian filtering. |
| TwinBLD 0.6.6 | Its editor module loaded during map creation. It has no runtime module in this distribution. |

The editor commandlet loaded all five editor modules. None loaded in Shipping.
The LandBLD materials are included in the launcher installation. Landscape
authoring, live traffic, OSM import, network replication and county-scale
performance were outside these probes.

### Two mesh checks did not pass

- **roadBLDAutomaticMesh**. The full-quality incremental rebuild and the later
  preview request produced no RoadGeo actor, registered RoadGeo triangles or
  RoadGeo trace hit. The successful explicit sweep is a separate API.
- **cityBLDLowrise**. The cooked style loaded. The direct actor in dynamic mode
  and a building spawned on a generated parcel both had floor data but zero
  visible mesh triangles at sampling time. An earlier direct instanced-mode
  test also produced none. This covers one style and these generation paths.

The script keeps both results in the report and warns on these two known
limitations. Missing presets, skipped generation calls or regressions in the
other checks fail verification. The JSON field `passed` means every capability
check succeeded, so it is false on the tested build.

WorldBLD's add-spline and add-instanced-mesh helpers returned null in the game
world. Unreal created those components directly. WorldBLD's static mesh bake
also returned null. The spline area helper returned twice the independently
measured area on this loop. Use the polygon measurement for simulation values.
For a future integration, keep the county simulation authoritative and feed
the verified geometry and parcel results to the existing Unreal renderers.

## Reproduce

A source build requires a licensed local UE 5.9 installation of the five
versions above. The supplied WorldBLD engine plugin had editor DLLs but no
Shipping manifests. The setup script copies its supplied source for project
compilation and the four kits with their matching precompiled files. It
preserves existing plugin directories. Run from the Unreal folder.

```powershell
$UE = 'E:\Unreal Engine\UE_5.9'
.\BuildTools\Install-CountyWorldBLD.ps1 -UE $UE -KitPlugins 'D:\YourUEProject\Plugins'
.\Build.ps1 -UE $UE -Step All
```

The source map is `/Game/Lab/WorldBLDLab`. To regenerate the test level
intentionally after editing its commandlet, run the following before cooking.

```powershell
& "$UE\Engine\Binaries\Win64\UnrealEditor-Cmd.exe" "$pwd\ProjectCounty.uproject" -run=CountyWorldBLDMap -ReplaceLab -NullRHI -unattended -nosound
```

The partition cook includes the default road preset, the low-rise style and
dependencies. During cooking only, the project caps WorldBLD, RoadBLD and
CityBLD textures at 1024 pixels. This keeps the classic and Unreal downloads
within the launcher's combined 1 GiB budget. Original textures are untouched.
Keep all licensed plugin folders local. Only required compiled runtime code
and cooked content travel in the game package. See the
[WorldBLD terms](https://worldbld.com/terms), sections 5 and 6.

To repeat an individual check on an extracted player, use
`BuildTools\Test-CountyWorldBLD.ps1 -PlayerRoot <Players\id> -View 2`.
Use view 1, 2 or 3. Results and a Direct3D 12 screenshot go to a new
`Local\WorldBLD\Run-*` directory, separate from the player's own data.
