# Compute Shaders

[Download Compute Shaders 0.2.0 (ZIP)](https://github.com/nickcapretta4737-beep/MillersTide/releases/download/compute-shaders-v0.2.0/ComputeShaders-0.2.0-Workshop.zip) · [Release notes](https://github.com/nickcapretta4737-beep/MillersTide/releases/tag/compute-shaders-v0.2.0) · [Miller's Tide on Steam](https://steamcommunity.com/sharedfiles/filedetails/?id=3853645585)

Watch moonlight move across the swell and follow your glowing wake after dark. Dive in daylight to see sunlight filter through the water. The add-on also draws cloud shadows, spray, lightning sparks, asteroid detail and the line between day and night in orbit.

This is an **optional client add-on**. Full effects start with Miller's Tide 0.3.22 and Spherical Worlds 0.3.2. Both worlds run independently. Servers and other players can leave it off. The add-on changes graphics only. It leaves saves, physics and networking alone.

## Installation

1. Use a 64-bit Windows client with Direct3D 11 and Shader Model 5 compute support. Install [BepInEx 5.4 and StationeersLaunchPad](https://stationeerslaunchpad.github.io/docs/slp/install/).
2. Close Stationeers. Extract the **ComputeShaders** folder from the linked ZIP into `Documents\My Games\Stationeers\mods`. You should see `ComputeShaders.dll` and the `About` folder together inside it.
3. If you already use the local preview, update its existing folder instead of adding a second copy. Keep the folder name for existing LaunchPad profiles.
4. Enable **Compute Shaders** in LaunchPad with one supported world. Leave the add-on off dedicated servers.

## Graphics options

Press **F8** to compare the view with standard graphics and press it again to return. **F9** shows FPS, recently active effects, transfer rates and GPU time per measured dispatch. That timing excludes transfers and the rest of the frame. Compare FPS at the same viewpoint and weather.

**Balanced** is the default. Choose **Performance** for smaller textures, **Ultra** for more detail or **Custom** to adjust individual effects. The master switch is under **Lighting → Enabled**. If your graphics device cannot run the effects, the world keeps its standard graphics.

## Building from source

From the repository root, use PowerShell 7 and the .NET 10 SDK with the Stationeers client and its mod loader installed.

```powershell
./client-compute/Build.ps1 -HardwareCheck
./client-compute/checks/Test-Bridge.ps1
./client-compute/checks/Test-Profiles.ps1
./client-compute/checks/Test-Runtime.ps1
```

The build compiles five shaders into `client-compute/Mod/ComputeShaders.dll` and tests them using the Direct3D software renderer. The hardware check also runs them on the graphics card. To package a local build, copy `Preview.png` and `thumb.png` from the download's `About` folder into `client-compute/Mod/About` and run `./client-compute/Package.ps1`. The compiled add-on and artwork are distributed in the release ZIP.

For bug reports, include the map and add-on versions, GPU, graphics profile and whether F8 changes the issue.
