# Miller’s Tide 0.3.27 performance notes

This is a local comparison of regular Miller’s Tide with the queued 0.3.26 build. The earlier 0.3.25 client spent 16.95 ms per frame on wind during a sample after wave 51. The [previous report](Performance-0.3.26.md) covers that trace and the first round of changes. No live 0.3.27 frame rate or GPU time has been measured. The offline workloads below run at different frequencies and cannot be added together to predict FPS.

## Base and ocean tests

| Offline workload | 0.3.26 | 0.3.27 |
| --- | ---: | ---: |
| Neighbor queries in a 36-turbine room with opposing open doors | 8,843 | 432 |
| Median survey time in that room, paired run | 2.25 ms | 0.90 ms |
| Isolated wet cells, 384 cells per test | 0.043 ms | 0.033 ms |
| Retained water, 2,048 cells per test | 0.344 ms | 0.316 ms |
| Active drainage through 384 openings | 0.855 ms | 0.827 ms |
| Waterline edit on one layer of a 6,400-cell base | 0.374 ms | 0.222 ms |
| Wave mesh clipping with 400 rooms | 0.202 ms | 0.171 ms |
| Ocean animation during a plankton bloom | 0.241 ms | 0.117 ms |

- Wind paths still account for each rotor's heading, aperture, path length and turns. The 40,560 paired readings agreed on airflow and cover. The extra work to store links can slightly slow a sealed room. Other layouts showed mixed results.
- The water comparison used four paired runs. The active-door test transferred the same 1,496,549.220 L in both builds. The crest test time was essentially unchanged. Water now waits for a pending doorway edit before following an old connection.
- Waterline and clipping times are medians of five paired runs. All 348 comparison meshes matched byte for byte. Smaller scenes showed mixed timing, including a 144-room case at 0.098 ms versus 0.106 ms.
- The bloom benchmark used five paired runs with .NET tiered compilation disabled. All six scenes matched their previous geometry and color digests. In 26,645 additional comparisons the maximum plankton intensity difference was under 0.000001.
- The vent comparison used simulated Unity calls. Across 1,000 frames, 870 visible meshes matched byte for byte and 130 frames remained hidden. Two active vents with unchanged geometry skipped 4,000 redundant index uploads over 4,000 frames. The plume and bubble positions still update.

## Multiplayer

Install matching versions on the dedicated server and clients. LaunchPad checks the airflow message version on join. The figures are serialized mod payloads for one client with 96 turbines, before LaunchPad or transport processing.

| Update | 0.3.26 | 0.3.27 |
| --- | ---: | ---: |
| Complete survey | 2,448 bytes | 2,472 bytes |
| One changed turbine | 2,448 bytes | 37 bytes |
| 95 changed turbines | 2,448 bytes | 1,283 bytes |
| Return to the last full survey | 2,448 bytes | 24 bytes |

The server sends a full set on join, when the turbine list or positions change, and every two seconds while turbines are present. Each intermediate update refers to the last full set. A lost update leaves the next one usable. The tests cover missing, reordered and duplicate packets, late joins, host changes, and the 4.5-second fallback to local checks. In 120 synchronized client frames there were no local turbine surveys.

## Repeating the checks

Run these commands in the regular MillerTides folder. The release checks build and run the regression suites and stress scenarios. The water benchmark prints timings, allocation counts and mesh digests.

```powershell
.\tools\TestRelease.ps1 -Workers 4
dotnet run -c Release --project verification/WaterViewChecks -- --bench
```

For an in-game comparison, sample the same save and view with `tideperf` before and after a wave. Keep graphics settings and the Compute Shaders preset fixed. Record average and p95 frame time, wind time and local surveys. A synchronized client should show server wind and zero local surveys. A host still performs its own checks. A steady 90 FPS requires about 11.1 ms per frame.
