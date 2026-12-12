# Project County · Terrain Workshop

## Play on Windows

[Download ProjectCountyLauncher.exe](https://raw.githubusercontent.com/Syntog/Project-County/main/ProjectCountyLauncher.exe)
or extract it from the repository ZIP. Select **Install game** on the first run, then
use **Play**. The launcher checks GitHub for the newest packaged Windows
build and updates the per-user installation automatically when the game
is closed. **Uninstall game** removes that installation and keeps your
terrain saves. The launcher can play an installed build while offline.

The `Play Windows` folder is also available for standalone play. Keep its
files and folders alongside `ProjectCounty.exe`.

Download the latest launcher executable to apply launcher updates. The
launcher updates the installed game automatically.

To rebuild the launcher on Windows, run `Launcher/build.ps1`. To publish a
game update, rebuild the Unity player and commit the refreshed
`Play Windows` folder to `main`. The launcher uses the latest commit that
changed that folder as the build version and displays its commit message
under **What’s new**.

## Open in Unity

Open this folder in Unity Hub using Unity 6000.2.6f2. Open
`Assets/Scenes/CedarCoast.unity` and press **Play**. The scene creates the map
at runtime. A Windows build is available under `Build/Windows` after running
**Project County → Build Windows Player** in the editor.

## Controls

### Coastline interface

- The bottom toolbar has **Terrain**, **Roads**, **Water**, **Cities** and **Farms**
  tabs. Click the selected tab or its chevron to collapse or expand the tray.
  Press Esc to dismiss an open panel or cancel a tool.
- **Overlays** (O) toggles the map layer panel. Its badge counts visible layers.
  Choose boundaries, roads, farms, city phases and contours independently.
  **Clear all** affects only visibility. **Farms → Automatic farms** controls growth.
- **Space** or the pause button stops water flow and automatic growth.
  Resume at the previous speed, or choose 1×, 3×, 5× or 10×. The clock shows
  elapsed simulated session time. Everyone in multiplayer needs the same game version.
  Only the host controls speed, pause, farm automation and saves.
- Workshop construction is free, so the treasury reads **Unlimited**.
  The population estimate uses 3 residents per house or farmhouse, 6 per duplex,
  24 per apartment building and 120 per tower. It updates with the map.
- The upper-right menu holds save, load, view and terrain history controls.
  The people button beside it opens multiplayer.
- Right mouse drag orbits. Middle mouse drag or WASD pans. Scroll to zoom.
- On the minimap, click to jump, use + and − to zoom, or expand the map
  from its upper right. The target returns to Cedar Coast. Click N or press Home
  to fit the full region.
- **Enter workshop** includes the expanded Cedar Coast map with 10 counties
  and 35 named city areas. Click a name to open its area panel. **Boundaries**
  toggles the map overlay.
- At local zoom, choose **Raise**, **Lower**, **Smooth**, or **Flatten** and
  drag over the ground. Set the radius and strength in the brush panel.
  Hold Shift to reverse raise or lower. The **Sample** button in Flatten
  picks an elevation from the ground.
- **Contour lines** toggles the topography overlay. Ctrl+Z and Ctrl+Y undo
  and redo individual strokes. **Save** and **Load** use a single local
  terrain save in Unity's application data directory.
- **F9** saves a local debug ZIP in `Documents/Project County Debug Captures`.
  It contains a screenshot, a diagnostic view for the active tool, recent
  Unity logs, up to 30 seconds of frame timings, and game and multiplayer
  state. Press **Shift+F9** to add a note or include the current map in the ZIP.
  Use **Open crash reports** in the launcher after a crash.
- **F10** saves one image with
  the HUD view on the left and the same view without the HUD on the right
  in `Documents/Project County ScreenCaps`. Both archives group images by
  build ID and title, with the release date recorded in `build-info.json`.
- Choose **Water**, aim the floating source ball at a depression, and hold
  the left mouse button to pour. Releasing stops the source and lets the water
  settle or spill downhill. Cut a channel below sea level to connect a dry
  basin to the ocean. **Test boat wake** opens a local ocean demo.
- Choose **Roads** and select an Interstate, Regional Highway, City Arterial,
  Collector, Rural Gravel, Local Street, or Narrow Lane. **Straight** uses two
  clicks. **Curved** uses a start, curve control point and end. **Parallel**
  follows the selected segment's alignment at the centerline spacing set in the panel.
  Move to the desired side and click to build. Snap to the centerline
  anywhere on an existing road. At-grade crossings and branches form
  junctions. End-to-end joins align the new bend with the existing road.
  Straight and curved placement continue from the last segment's endpoint.
  Right-click to cancel an active placement.
  The blueprint shows pavement, rock cuts in tan, and embankments in green.
  The cursor box shows the grade and total turn with recommendations for the selected road.
  Amber marks an advisory and red marks a blocked placement.
  **Remove** deletes a segment and releases its terrain grading.
- Choose **Place City** and click dry, mostly flat ground to start a town
  with a local street and three houses. Towns use existing city limits or
  receive a fixed starter boundary on unincorporated land. They fill
  available frontage on eligible streets, including player-built roads,
  before extending their street network. When a town reaches its limits
  and runs out of room, houses can upgrade to duplexes, apartments, then
  skyscrapers on the same lots. Select the town to see its building counts
  and highlighted boundary.
- Build local or gravel roads beside dry, open land outside cities to attract
  farms. Each starts with a farmhouse, two freeform parcels and a gravel
  access spur. New parcels have a 9% chance to be wooded. Farms fill
  suitable land along roads and around their existing parcels. Hover over
  a farmhouse or parcel to see the property boundary, acreage and parcel
  counts. You can build roads through fields. A dead end leaves one
  connected parcel, while a full crossing splits the land into two.

Water flow runs on a background worker and settled tiles stop stepping.
The host owns the water state in multiplayer. Lakes and channels retain
their water levels in terrain saves. Run **Project County → Verify Water**
for the basin, volume conservation, idle, save, and multiplayer checks.

## Extending the map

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

The save stores edited elevation samples separately from the base terrain.
If the generator changes, retain the previous generator or add a save
migration before accepting older saves with the new terrain. Run
**Project County → Verify Terrain Data** to check cross-tile edits, history,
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
