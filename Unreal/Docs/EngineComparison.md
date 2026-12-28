# Unreal 5.9.0 vs 5.7.1 on the 250-mile coast

**Recommendation.** Keep 5.7.1 on main while 5.9 stays on the test branch. The newer engine gives the map and town views more rendering headroom on this PC. It made little difference in the forest and while waiting on new terrain. Investigate the offscreen pauses before relying on 5.9 for automated captures.

## Windowed results

These are the means of two launches per engine. The game normally caps rendering at 120 FPS. This test lifts the cap to measure available headroom. The 99th percentile shows how long a slow frame took in each scene, averaged across the two runs. Lower times are better.

| Scene | 5.7.1 FPS | 5.9.0 FPS | FPS change | 5.7.1 p99 | 5.9.0 p99 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 250-mile overview | 459.4 | 480.4 | +4.6% | 2.97 ms | 2.89 ms |
| Town | 468.5 | 502.0 | +7.2% | 2.97 ms | 2.86 ms |
| Dense grove | 150.9 | 150.4 | −0.3% | 7.58 ms | 7.76 ms |
| Streaming route | 286.2 | 289.3 | +1.1% | 8.65 ms | 8.75 ms |

| Other measurement | 5.7.1 | 5.9.0 |
| --- | ---: | ---: |
| Generate world | 38.87 s | 39.10 s |
| Mean streaming request latency | 345 ms | 349 ms |
| Slowest streaming frame across both runs | 41.4 ms | 47.9 ms |
| Streaming frames over 33.3 ms per route | 4 | 4 |
| Peak player working set | 1,789 MiB | 1,927 MiB |

Neither version exceeded 50 ms per frame in the timed windowed scenes. Both still had occasional slow frames on the route. Each build spent about a third of a second getting a new view ready while frames continued to render. The 4 ms difference between engine averages was smaller than the spread between the two 5.7.1 runs. These short tests on one PC do not establish a general performance gain for all hardware, maps or settlement sizes.

All 152 view records agreed on scene and camera data across eight launches. The rendered map contained 5,079 roads, one settlement and 6,075 residents. See [run results](EngineComparison/Results.csv), [camera and scene data](EngineComparison/Views.csv), [per-view latencies](EngineComparison/Latency.csv) and the [screenshot comparison](EngineComparison/index.html). Each launch has four scene rows. The generation time and peak working set repeat across the rows for that launch.

## Simulation and save compatibility

In a separate host-only test, both versions opened copies of the same new 5.7.1 save and resumed at the saved speed. After 36 simulated seconds the four sessions had gone from 5,700 residents and 5,036 roads to 5,877 residents and 5,079 roads. All retained 1,900 farms. They saved and reopened successfully, and all four saved water files matched byte for byte. The test used disposable profiles and did not open any player saves.

The 5.7.1 host averaged 4.26 simulated seconds per real second and the 5.9.0 host averaged 4.16. The first pair measured 4.14 and 4.13, while the reversed pair measured 4.39 and 4.18 respectively. These timings include local file communication and scene snapshots. Both builds run the same simulation source outside Unreal, and the spread between repeats is too large to attribute a speed change to the engine. See [host results](EngineComparison/Simulation.csv).

## Test setup

Both Windows Shipping builds start from Project County `c9bd244f6aa8e2e7c6075a21677923c2b033251f`. The comparison uses the same benchmark source, PCW21 generator, simulation sources and game assets. The 5.7.1 build uses its existing native asset cook. The 5.9.0 build cooks those sources again. Both run the staged player with D3D12 and a separate local CountyHost process.

| | Baseline | Candidate |
| --- | --- | --- |
| Unreal release | 5.7.1 CL 48512491 | 5.9.0 CL 61469031 |
| MSVC x64 | 14.38.33145 | 14.50.35739 |
| Windows SDK | 10.0.22621.0 | 10.0.26100.0 |

Hardware was a Core i9-14900KF, 64 GB RAM and GeForce RTX 4080 SUPER 16 GB with driver 621.24 on Windows 11 build 26300. MSVC 14.38 failed to compile 5.9 engine headers and 5.9 rejected the installed 14.51 compiler. The candidate used 14.50 through an isolated Unreal AutoSDK. This measures the upgrade as built, including compiler, engine defaults and shader changes.

### Repeated scenes

Each launch generates `PCW21-CO-360183-50-50-50-50-R`, a 402,336 m square with regional roads. Generation time runs from the new world request through the first ready view, including the minimap. The test places a city with a target of 125 households at the suggested site and advances three 180-second simulation steps. The clock stays paused during rendering measurements.

| Scene | Camera span | Pitch | Workload |
| --- | ---: | ---: | --- |
| Overview | 402,336 m | 90° | Entire map centered at 201,168 m on each axis |
| Town | 1,100 m | 79° | Settlement near 195,176 m east and 188,300 m north |
| Grove | 275 m | 23° | Forest at 191,680 m east and 193,728 m north |
| Streaming | 275–23,000 m | 23–64° | Two laps of eight camera jumps, 250 ms dwell after each view is ready |

Both test modes render at 1920 × 1080, High, 100% resolution with HUD hidden, no dynamic resolution, no VSync and the 120 FPS game limit removed for this test only. Each fixed camera warms up for two seconds and records six seconds. Frames use wall-clock intervals between game ticks. Streaming includes waits for host replies, terrain preparation and World Partition. Only one timed player runs at once, in order 5.7.1, 5.9.0, 5.9.0, 5.7.1. The first set runs with `-RenderOffscreen`. The second uses the D3D12 windowed path, launched hidden, without that flag. The test does not measure monitor refresh or input latency.

### Visual comparison

Open the [local comparison page](EngineComparison/index.html) after checking out the branch. Drag the divider over each of the three cameras. The six PNGs were captured separately from timing runs. The positioning and scene counts matched. Mean absolute RGB differences were 1.00 per channel in the overview, 0.19 in the town and 2.85 in the grove on an 8-bit scale. Shading and fine foliage differ slightly. These images check only the three sampled viewpoints.

The runner compares all 19 view records per launch, including camera, map, grid, objects, partition proxies and settlement counts. Request latency ends at the first ready HUD tick. It excludes display latency. Memory is peak player working set before CSV export, excluding the host and GPU. The FPS results describe uncapped throughput on this PC. In ordinary play the 120 FPS limit can mask large differences above that rate.

### Offscreen results

The automated offscreen run produced a different result from the windowed test. It warrants a separate performance check for automated captures and tests that run without a window. Here are arithmetic means over two launches per version.

| Offscreen measurement | 5.7.1 | 5.9.0 |
| --- | ---: | ---: |
| Overview FPS | 460.7 | 485.5 |
| Town FPS | 470.8 | 509.6 |
| Grove FPS | 150.0 | 155.1 |
| Grove 99th percentile frame time | 8.0 ms | 243.0 ms |
| Streaming FPS | 284.5 | 299.2 |
| Streaming 99th percentile frame time | 8.8 ms | 37.1 ms |
| Mean streaming request latency | 354 ms | 411 ms |
| Peak player working set | 1,782 MiB | 5,723 MiB |
| World generation | 39.01 s | 38.73 s |

Each offscreen 5.9 run had 21 grove frames and 29 streaming frames over 50 ms, compared with zero for 5.7.1. The longest interval reached 505 ms. With the camera parked in the grove, these pauses occurred without a new terrain mesh being applied. The tests isolate a difference between rendering paths. They do not identify the underlying cause.

### Windows validation

The 5.9 editor build, game build, Windows cook and extracted player passed. The packaged player passed road, interface, city placement, overlay restoration, settlement and World Partition checks, including streaming away from and returning to all 16 cells. The branch launcher verified 3,725 files from 290 parts and passed its own render and save test. The compressed player is 578.2 MiB, down from 597.4 MiB on main.

## Reproduce

Use two clean worktrees. Keep the candidate on `unreal-5.9-benchmark` and check out `c9bd244` detached for the baseline. Copy only the three benchmark source files into the disposable baseline before building. From the candidate repository root in PowerShell 7, with the baseline at `..\County57`, run the following.

```powershell
$baseline = (Resolve-Path ..\County57\Unreal).Path
$candidate = (Resolve-Path .\Unreal).Path
foreach ($file in 'CountyGame.h','CountyGame.cpp','CountyBenchmark.cpp') {
    Copy-Item -LiteralPath "$candidate\Source\ProjectCounty\$file" -Destination "$baseline\Source\ProjectCounty\$file"
}
& "$baseline\Build.ps1" -UE 'E:\Unreal Engine\UE_5.7' -Step All
& "$candidate\Build.ps1" -UE 'E:\Unreal Engine\UE_5.9' -Step All
```

Use the Windows directories from the two successful diagnostic stages. Replace the run IDs below with those printed by each build. Keep other GPU and build workloads idle.

```powershell
$a = "$baseline\Local\Diagnostics\Run-<baseline>\Windows"
$b = "$candidate\Local\Diagnostics\Run-<candidate>\Windows"
& "$candidate\BuildTools\Test-CountyEnginePair.ps1" -Baseline $a -Candidate $b -ScreensOnly
& "$candidate\BuildTools\Test-CountyEnginePair.ps1" -Baseline $a -Candidate $b -Pairs 2
& "$candidate\BuildTools\Test-CountyEnginePair.ps1" -Baseline $a -Candidate $b -Pairs 2 -Present
& "$candidate\BuildTools\Test-CountySimulationPair.ps1" -Baseline "$baseline\Local\Simulation\CountyHost.exe" -Candidate "$candidate\Local\Simulation\CountyHost.exe"
```

The engine runner writes `Local\EngineBench\<run>\summary.csv` and raw per-frame and per-view CSVs inside each profile's `Saved\CountyTests`. The host runner uses copies of one freshly generated 5.7.1 save in `Local\SimBench\<run>`. It checks the clock, camera, map, roads, farms, population and speed when loading, advancing, saving and reopening. It uses a separate 36-second simulation scenario, including ten warmup ticks and 80 measured ticks of 0.4 simulated seconds each.
