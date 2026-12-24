Compute Shaders 0.5.1

Optional client graphics for stock and custom Stationeers worlds.
Use it in solo play or when joining a server. Each player chooses independently.
Leave it off dedicated servers. No save changes or extra network messages.

Setup
- Requires 64-bit Windows with Direct3D 11 and Shader Model 5 for GPU effects.
- Install BepInEx 5.4 and StationeersLaunchPad on your client.
  https://stationeerslaunchpad.github.io/docs/slp/install/
- Steam subscribers can use the Workshop copy directly. Enable only one
  copy of the add-on in each pack.
- For manual installation, close Stationeers and place the ComputeShaders
  folder under Documents/My Games/Stationeers/mods. If upgrading a local
  copy, replace its contents in the existing folder to preserve your profiles.
- Enable Compute Shaders in your client pack. No particular map is required.

All maps
- Balanced and Performance lower the lamp shadow limit after sustained
  FPS drops. They can reduce active ambient occlusion too. Detail comes
  back gradually. Ultra leaves shadow settings alone. Custom follows Balanced.
- Set Target FPS from 30 to 144. The default is 120. The controller checks
  reported limits against sustained gameplay and leaves your settings alone.
  F10 records any limit consistently exceeded. Actual FPS varies by scene.
- The first upgrade from 0.3.0 changes its old 90 FPS default to 120.
  Pick 90 again after updating if you prefer that target.
- Under load, repeated parts can share uploads and hidden machinery can
  combine rotation updates. Small parts can cast shadows over a shorter
  range. These features also work without GPU compute support.
- A busy GPU can use fewer sun cascades and smaller shadow maps when
  the game supplies reliable frame timings.
- Balanced and Custom can run GPU visibility tests when many distant machine
  animations need them. They affect animation frequency only.
- Automatic benchmarking compares one active adjustment at a time while
  FPS stays low and the camera is steady. Shadows may change briefly.
  Repeated slowdowns or very consistent ties switch that adjustment off for
  this profile until you leave the world. Uncertain results stay unchanged.
- Disable any of these options individually under All maps. Ultra keeps
  the game's native detail. Custom follows Balanced for base optimizations.
- Choose Natural, Shadow Detail, Vivid or Off. Automatic pauses Natural
  under load on Balanced and Custom. Performance skips all color filters.

Hotkeys
- In LaunchPad, select Compute Shaders > Mod Settings > Hotkeys.
  Click the current key and press a replacement. Escape cancels.
  Default restores a key. Choosing the other shortcut swaps them.
  Changes save locally. Graphics > Shortcuts disables all three controls.
  The instructions below use the default keys.

Try it
- In a dim room try Shadow Detail. On Miller's Tide 0.3.22+ or Spherical
  Worlds 0.3.2+ you can also see moonlight and glowing wakes on the ocean.
- Press F9 to show the monitor. Face the same busy scene, wait for automatic
  tests to finish, then stay still for 15 seconds. Press F8 for standard
  graphics and wait another 15 seconds. Press F10 to save both samples,
  then F8 again to return. Repeat for any other profile.
- F10 writes a text file under BepInEx/config/ComputeShaders-Reports with
  hardware details, resolution, recent FPS, p95 and p99 frame times and
  automatic test results. Only you choose whether to share it. No uploads.
  Samples expire after two minutes or when leaving the world.
- F9 shows the target and active adjustments. Monitoring means
  the controller is watching frame times. Active means a change is in use.
  The map effect count covers extras requested by the map itself.
- The monitor shows recent worst and p99 frame times. At 120 FPS, each frame
  has about 8.33 ms. A high p99 can reveal stutters even at a high average.
  CPU and GPU labels need fresh, consistent timing samples from the game.
- If the connection to a supported map fails, the add-on retries three
  times. Check F9 for details. You can press F8 twice to try again.
- For extra map effects, GPU time is the mean per measured
  dispatch. It excludes transfers, drawing and other game work. MiB/s
  measures completed output transferred to the client. Active passes depend
  on the scene. A missing timestamp is shown as unavailable.

Settings
- Lighting / Enabled switches the whole add-on on or off. GPU status shows
  current activity and hardware support. This retains the old master setting.
- Graphics / Profile starts at Balanced. Performance skips extra map effects,
  color filters and GPU visibility. Ultra keeps full detail. Custom tunes
  each map effect.
- Custom covers ocean, wave, reflected light, bioluminescence, clouds,
  atmosphere, cloud shadows, underwater lighting, particles, asteroid
  detail and orbital lighting. Off restores the standard view for that group.
- Graphics / Shortcuts can disable all three keys. Monitor is also a setting.
- Graphics / Adaptive map effects uses smaller textures on Balanced while
  FPS stays low. Custom and Ultra keep their selected detail.

The GPU builds three color tables once. Extra map effects send packed
textures and particle records back to Unity at limited rates.
It can cost GPU time and bandwidth. Results vary by scene and hardware.
If it cannot run, the maps retain their own rendering and simulation.

Support
- Start a discussion on the Compute Shaders Workshop page or leave a comment.
  Include the map and mod versions, GPU, graphics profile, where the issue
  occurs and whether it goes away when you press F8.
