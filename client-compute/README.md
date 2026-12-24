# Compute Shaders

[Compute Shaders on Steam](https://steamcommunity.com/sharedfiles/filedetails/?id=3859816054) · [Release notes](CHANGELOG.md) · [Miller's Tide on Steam](https://steamcommunity.com/sharedfiles/filedetails/?id=3853645585)

**Version 0.5.1** targets 120 FPS by default and adapts rendering in busy bases on stock and custom maps. The [archived 0.2.0 release](https://github.com/nickcapretta4737-beep/MillersTide/releases/tag/compute-shaders-v0.2.0) has the original map-specific features only.

This is an **optional client add-on**. It needs no particular map. Servers and other players can leave it off. It leaves saves, physics and networking alone. Miller's Tide 0.3.22+ and Spherical Worlds 0.3.2+ also provide ocean, cloud, underwater and orbital effects.

## Installation

1. Install [BepInEx 5.4 and StationeersLaunchPad](https://stationeerslaunchpad.github.io/docs/slp/install/). GPU effects need a 64-bit Windows client with Direct3D 11 and Shader Model 5 compute support. Other clients can still use the timing monitor, shadow budgets, animation and material optimizations.
2. Subscribe to [Compute Shaders on Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3859816054). Steam subscribers can use the Workshop copy directly.
3. For a manual install, close Stationeers and place the **ComputeShaders** folder in `Documents\My Games\Stationeers\mods`. If you already use the local preview, update its existing folder to preserve your LaunchPad profiles. Enable only one copy.
4. Enable **Compute Shaders** in your client pack. Leave the add-on off dedicated servers.

## All maps

In LaunchPad open **Compute Shaders → Mod Settings → All maps**. **Target FPS** defaults to 120 and accepts 30–144. It guides the response to slow frames. The controller checks VSync and the game cap against two seconds of sustained gameplay. If the frame rate exceeds a reported limit consistently, it uses the next applicable limit or your target for the rest of the session. Changing the limit triggers another check. If the cap is below 30 the controller leaves the game's settings alone. The upgrade from 0.3.0 treats a saved 90 as the old default. Other targets carry over. You can select 90 again after updating.

Busy bases can use these independent controls after sustained slow frames. Ultra leaves these optimizations off.

| Control | What changes |
| --- | --- |
| Repeated structures | Reuses matching material arrays for instanced parts and invalidates them on changes. Pauses when there is no reuse. |
| Machine animations | Combines distant hidden rotations on compatible turbines, vents, crushers and centrifuges. The game continues to run their production and power logic. |
| GPU visibility | Balanced and Custom check distant animation work against a coarse view of solid walls and terrain. Only starts with at least 24 candidate rotations per frame for six frames. Suspends on likely GPU pressure. Never hides geometry. |
| Small part shadows | Limits eligible part/device shadows to 6/10 m on Balanced and Custom or 4/7 m on Performance. Keeps shorter native ranges. |
| Adaptive sun shadows | On likely GPU pressure, limits four shadow cascades to two and caps shadow map resolution at High or Medium on Performance. |

**Adaptive shadows** reacts after two consecutive slow seconds and steps down again if the slowdown persists. Stationeers selects the nearest eligible lamps. The controller also reduces samples or resolution on an active ambient occlusion effect. Each step recovers after about eight seconds near the target. It never raises your original quality settings.

| Profile | Lamp shadow limit under sustained load | Automatic world color |
| --- | --- | --- |
| Performance | 2, then 1 | Off |
| Balanced or Custom | 4, then 2 | Natural until under load |
| Ultra | Game setting | Natural |

On Balanced, Ultra or Custom choose **Natural**, **Shadow Detail** or **Vivid** to keep that look, or **Off** to skip the pass. The GPU produces three 16 KiB color tables once. The camera uses one table to adjust the world image. Automatic can remove the extra drawing cost while FPS is low.

## Graphics options

To change a shortcut, select **Compute Shaders → Mod Settings → Hotkeys** in LaunchPad. Click the key, then press a replacement. **Escape** cancels. **Default** restores the original key. Choosing the other action's key swaps the bindings. Each player’s keyboard settings save locally. Turn off **Graphics → Shortcuts** to disable all three. The instructions below use the defaults.

Press **F8** to compare with standard graphics and press it again to return. **F9** shows FPS, the worst frame and the 99th percentile over up to 240 recent frames. At 120 FPS each frame has about 8.33 ms. CPU and GPU labels are estimates based on fresh paired timings. A missing label can mean the game did not expose enough data. Timings for individual map effects exclude transfers and the rest of the frame. Compare the same view and weather for at least 15 seconds per setting.

**Balanced** is the default. It uses smaller map effects under load when **Graphics → Adaptive map effects** is enabled. **Performance** skips color filters, GPU visibility and all added map effects. **Ultra** keeps full effects and native shadow settings. **Custom** lets you adjust individual effects. The master switch is under **Lighting → Enabled**.

**All maps → Automatic benchmarking** runs by default during sustained slowdowns. With a steady view, it tests active adjustments using two comparisons in opposite orders. Shadows may briefly change. Consistent slowdowns and clear ties switch off that adjustment for the profile until leaving the world. Conflicting or noisy readings leave the adjustment unchanged. Moving the camera or opening a menu interrupts a test. Ultra skips automatic testing.

To compare at a busy base, open **F9**, wait for active tests to finish and keep the camera still for 15 seconds. Press **F8** to see standard graphics, wait another 15 seconds and press **F10** before returning with F8. The local text report in `BepInEx/config/ComputeShaders-Reports` includes hardware, resolution, recent FPS, p95 and p99 frame times and automatic test results. Nothing is uploaded. You can share the text file without sending a client log.

The comparison excludes automatic test windows and the first two seconds of warmup. It needs at least five measured seconds and 60 frames per mode with matching FPS targets. Each sample covers up to 15 seconds or 4096 frames. Results expire after two minutes or upon leaving the world. Changes in the scene, weather and base activity can affect the comparison.

**Lighting → GPU status** and **F9** show actual adjustments. **Monitoring** means adaptive shadows are checking frame times. **Active** means an adjustment or effect is in use. For example, **Lamp shadows 8 → 2** means the client can render shadows from up to two eligible lamps. The extra map effect count tracks recent GPU outputs requested by a map. General color and shadows are reported separately.

A lost connection to Miller's Tide or Spherical Worlds triggers up to three automatic retries for their extra effects. General graphics work independently. If the client log reports `Optional graphics disabled`, include that line in a bug report. You can press F8 twice to retry without rejoining.

## Building from source

From the repository root, use PowerShell 7 and the .NET 10 SDK with the Stationeers client and its mod loader installed.

```powershell
./client-compute/Build.ps1 -HardwareCheck
./client-compute/checks/Test-Bridge.ps1
./client-compute/checks/Test-Profiles.ps1
./client-compute/checks/WorldBudget/Test-WorldBudget.ps1
./client-compute/checks/FrameDiagnosis/Test-FrameDiagnosis.ps1
./client-compute/checks/OptimizerTrials/Test-OptimizerTrials.ps1
./client-compute/checks/PerformanceReport/Test-PerformanceReport.ps1
./client-compute/checks/BatchDetail/Test-BatchDetail.ps1
./client-compute/checks/MachineDetail/Test-MachineDetail.ps1
./client-compute/checks/Visibility/Test-Visibility.ps1
./client-compute/checks/StructureDetail/Test-StructureDetail.ps1
./client-compute/checks/SunDetail/Test-SunDetail.ps1
./client-compute/checks/Test-Runtime.ps1
```

The build compiles seven shaders into `client-compute/Mod/ComputeShaders.dll` and tests them using the Direct3D software renderer. The hardware check also runs them on the graphics card. To package a local build, copy `Preview.png` and `thumb.png` from the download's `About` folder into `client-compute/Mod/About` and run `./client-compute/Package.ps1`. The compiled add-on and artwork are distributed in the release ZIP.

For bug reports, include the map and add-on versions, GPU, graphics profile and whether F8 changes the issue.
