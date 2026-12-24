# Compute Shaders

## 0.5.1 · Busy base performance

- Check reported VSync and game limits against two seconds of actual gameplay. F10 records any limit the game consistently exceeds.
- Keep unrelated material data cached when an active device changes one property.
- Combine up to 16 hidden rotor updates in Performance and check offscreen machines in large groups. Visible machines keep their full motion.

## 0.5.0 · Measured performance

- Performance now skips extra map effects, GPU visibility checks and color filters. Balanced scales back effects under load. Ultra preserves full detail.
- Compare individual optimizations while the camera is steady. Switch off changes that repeatedly slow this PC down or make no measurable difference. Keep uncertain results unchanged.
- Reduce CPU work for repeated structures and hidden machines. Keep visible rotations smooth and leave simulation alone.
- Compare your profile with standard graphics using F8 and F9. Save a local FPS and frame time report with F10. All three shortcuts are adjustable.

## 0.4.0 · Busy bases

- Set a 120 FPS target by default. The controller respects VSync, lower frame caps and custom targets.
- Reduce repeated material uploads and hidden machine animation work in busy bases. GPU visibility checks scale back when they stop helping.
- Adjust small part shadows and shadow maps under sustained load. Keep simulation and device logic running normally.
- See recent frame times and likely CPU or GPU limits with F9 when the game provides timings. Compare with F8.
- Keep client optimizations available on computers without compute support. Balanced and Performance can also reduce the cost of extra map effects.

## 0.3.0 · All maps and multiplayer

- Adaptive shadows and GPU color now work in any world without a server plugin. F9 shows the effective FPS target, shadow adjustments and current color mode.
- Choose Natural, Shadow Detail or Vivid. Performance skips automatic color processing. Toggle the add-on off to restore the original view and shadow settings.
- Rebind the graphics comparison and performance monitor in LaunchPad under Mod Settings → Hotkeys.
- Retry a lost graphics connection up to three times on supported maps, even with the monitor closed.
- F9 and the settings panel now distinguish connection trouble from a scene with no visible effects. Check the client log for details if retries fail.

## 0.2.1 · Live GPU status

- GPU status and F9 show the selected profile and a live count of active effects. The settings panel works even when F9 is off.
- Count each effect once as GPU results arrive. Ready means the add-on is waiting for a visible effect. Activation is automatic.

## 0.2.0 · First Workshop release

- Added water, sky, weather and orbital effects for Miller's Tide and Spherical Worlds.
- Added Performance, Balanced, Ultra and Custom profiles.
- Added F8 to compare the current scene and F9 to monitor performance.
- Included Workshop cover art, a setup guide and compatibility details.

## 0.1.2 · Local preview

- Renamed the optional orbital lighting add-on to Compute Shaders while preserving existing settings.
