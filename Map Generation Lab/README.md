# Project County · Map Generation Lab Version 1

Open **Map Generation Lab.html** in a recent desktop browser. Copy that single file to another computer to run the lab offline. It works independently of the Unity project.

## Choose and tune a landscape

1. Open **Map type** and choose Coastal, Plains, Mountains, Rolling Hills, Great Lakes, River Valley, Archipelago or Mixed. **Random** chooses one of these eight from the seed number.
2. Enter six digits in **Map seed** and press Enter, or choose **New seed** to roll a fresh number. The lab keeps your county count. Changing the landscape keeps the number. A different landscape or a new number starts the four sliders at 50.
3. Adjust **Rivers** for tributaries, **Lakes** for basin filling, **Hills** for relief and **Ocean** for shoreline position. The sliders tune the same landscape. Water can cover existing river segments. Inland landscapes disable Ocean and store its value as 50. **Reset** returns all four settings to 50.
4. Choose **Compare** to pin the current map on the left. Tune the right side, paste a full code or load a saved map. Drag the divider to compare. The curved arrow on the left restores the reference map.

## Inspect fertility and county boundaries

Use **Fertility** and **County lines** independently or together over Terrain, Elevation or Buildable. Both sides of Compare use the same overlay selections. Hover over land for a reading. With either overlay active, click land to inspect the site score, county name, dry area, average fertility and share of land scoring at least 70.

- **Fertility** estimates soil quality from 0 to 100. The seed sets broad soil patterns. Freshwater, coastal salt exposure, elevation and slope influence local values. Water has no score. Terrain edits can change local scores and county averages.
- **County lines** combine survey lines with features such as major rivers and ridges on the original terrain. Slider edits keep the boundaries fixed, even if a shoreline shifts. Change **County count** from 4 to 16 to redraw the boundaries without changing the terrain or soil. The default is eight.
- **Buildable** highlights dry land at least 4 m and under 1,600 m above sea level with a slope below 8%. This planning estimate is independent of fertility.

Each map covers 80 × 56 miles. Zoom with the wheel or + and −, pan by dragging or using the arrow keys, and press Home with the map focused to fit the full region.

## Share a map offline

Version 1 of the lab uses the PC2 seed format for new maps and still opens PC1 maps. The prefix identifies the generation rules for each map.

**Save** bookmarks a map in local browser storage. To reproduce the exact terrain, fertility and county boundaries elsewhere, use the copy button beside **Map seed**. Paste the **full code** in the other computer's lab and press Enter. Six digits alone use the selected map type and county count with default sliders. Visibility, zoom and pan are local display choices.

For example, `PC2-RV-004812-84-36-67-50-11` selects River Valley, seed 004812, Rivers 84, Lakes 36, Hills 67, Ocean 50 and 11 counties. Random records the actual landscape type in the code.

Older bookmarks and codes such as `PC1-360183-70-40-55-45` still open the original **Classic coast** with both overlays available. Changing the county count converts that map to PC2 Coastal and preserves its terrain.

## Export

Export covers the entire current map, including areas outside the viewport. In Compare, it uses the map on the right.

- **Current view** saves a PNG of the base view with active overlays. It omits the controls and ordinary place labels.
- **Fertility map** saves a PNG with full-strength fertility colors. **County boundaries** saves lines and county names on a transparent PNG.
- **County data** saves a CSV of county IDs, names, dry area in square miles, mean fertility and percentage of dry land scoring at least 70.
- **Seed & settings** saves JSON containing the map code and settings.
- **Heightmap** stores ground elevation including underwater beds on a 1,280 × 896 grid, north first, at 100.584 m per sample. Choose 16-bit grayscale PNG or headerless unsigned 16-bit little-endian RAW. Convert either to meters with `(sample - 8192) / 8`. The heightmap excludes water surfaces.

## Development

Use Node 24 in this directory. No packages are required.

- Run `node source/previews.mjs` after changing landscape generation or terrain rendering to regenerate the map type thumbnails.
- Run `node source/bundle.mjs` to rebuild the standalone file.
- Run `node --test source/*.test.cjs` to check the bundle, terrain, overlays, code handling and exports.

Keep PC1 and PC2 compatible with existing codes. Tests pin known outputs for elevation, water, terrain colors, fertility and county IDs. Give incompatible generators a new prefix and preserve older versions for shared codes.
