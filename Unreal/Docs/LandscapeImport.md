# Inspect a county as an Unreal Landscape

In an offline game, frame the terrain you want to study. Under **Terrain** open **View & light**, select **Export .r16** and then **Open exports**. Each export creates a separate `County_` folder. Keep `Terrain.r16` and `Terrain.json` together. A small area gives finer detail because every square has 505 samples along each side.

The exported ground includes sculpting and road grading. Buildings, roads as meshes, trees, water surfaces and the running simulation stay in the game. Editor changes stay in the resulting inspection level.

## Create a native map

Run PowerShell from the project's `Unreal` directory. The following selects the latest completed export for the current Windows user. To choose a different export, assign its absolute folder path to `$tile` instead.

```powershell
$exports = Join-Path $env:LOCALAPPDATA 'Mil Caminos\Unreal\Saved\Counties\Landscapes'
$tile = Get-ChildItem -LiteralPath $exports -Directory |
    Where-Object { $_.Name -cmatch '^County_[0-9a-fA-F]{32}$' } |
    Sort-Object LastWriteTime -Descending |
    Select-Object -First 1 -ExpandProperty FullName
.\BuildTools\Import-CountyLandscape.ps1 -CountySource $tile -CheckOnly
```

**CheckOnly** reads the export and prints the actor transform without launching Unreal. The next two commands need the Unreal 5.7 Windows editor, a DirectX 12 GPU and the project's C++ build tools. Adjust `$UE` for your installation.

```powershell
$UE = 'E:\Unreal Engine\UE_5.7'
.\Build.ps1 -Step Editor -UE $UE
.\BuildTools\Import-CountyLandscape.ps1 -CountySource $tile -UE $UE
```

The script runs the **CountyLandscapeImport** commandlet. It creates one independent editor level with a native Landscape actor, an editable height layer, a slope material and daylight. It reads back all 255,025 heights before saving. The editor log goes to `Local\LandscapeImports`. Use a local fixed disk and keep the original export folder name. If that map already exists, export a new tile.

Open the project in Unreal Editor. In the Content Browser, navigate to **Content → Generated → Landscapes** and open the map matching the export folder. Select **County terrain** in the Outliner, press **F** to frame the terrain, and switch to Landscape mode to inspect or sculpt it. The game startup level stays unchanged.

## Manual import

If the commandlet is unavailable, use **CheckOnly** to see the settings. A computer with Unreal Editor is required to create the map. In a new empty level, open **Landscape → Manage → Import from File** and choose `Terrain.r16`.

| Setting | Value |
| --- | --- |
| Heightmap | 505 × 505, unsigned 16-bit little endian |
| Section size | 63 × 63 quads |
| Sections per component | 1 × 1 |
| Components | 8 × 8 |
| Flip Y | Off. The first row is north. |
| Scale | X and Y equal `xyScale`, Z equals `zScale` in Terrain.json |
| Actor location after import | X and Y equal `-252 × xyScale`, Z equals `zOffset` in cm |

After importing, verify the actor location in Details and save as a new level. A manual import supplies the ground only. Add lighting and apply the material of your choice.
