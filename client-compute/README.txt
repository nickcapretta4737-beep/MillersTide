Compute Shaders 0.2.0

Optional client graphics for Miller's Tide 0.3.22 and Spherical Worlds 0.3.2.
Both maps work without this add-on. Each player chooses independently.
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
- Enable Compute Shaders and one of the two maps in your LaunchPad pack.
  Older Spherical Worlds versions with lighting support retain that feature.

Try it
- Watch the shoreline at night. Look for reflected light in the ripples and
  a glowing trail as you swim. In daylight, dive just below the surface.
- Press F8 to switch temporarily between standard and enhanced graphics.
  Give the new view a moment to load. F9 toggles the monitor. Compare FPS
  while looking at the same scene from a fixed position for several seconds.
- The monitor lists recent GPU outputs. GPU time is the mean per measured
  dispatch. It excludes transfers, drawing and other game work. MiB/s
  measures completed output transferred to the client. Active passes depend
  on the scene. A missing timestamp is shown as unavailable.

Settings
- Lighting / Enabled switches the whole add-on on or off. GPU status shows
  current activity and hardware support. This retains the old master setting.
- Graphics / Profile starts at Balanced. Choose Performance for smaller
  textures, Ultra for more detail or Custom for individual quality controls.
- Custom covers ocean, wave, reflected light, bioluminescence, clouds,
  atmosphere, cloud shadows, underwater lighting, particles, asteroid
  detail and orbital lighting. Off restores the standard view for that group.
- Graphics / Shortcuts can disable both keys. Monitor is also a setting.

The add-on calculates visual detail on a separate D3D11 device. It sends
packed textures and particle records back to Unity at limited rates.
It can cost GPU time and bandwidth. Results vary by scene and hardware.
If it cannot run, the maps retain their own rendering and simulation.

Support
- Start a discussion on the Compute Shaders Workshop page or leave a comment.
  Include the map and mod versions, GPU, graphics profile, where the issue
  occurs and whether it goes away when you press F8.
