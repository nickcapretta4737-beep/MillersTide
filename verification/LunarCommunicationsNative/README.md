# Lunar communications check

Use a disposable offline Stationeers client copy with a separate Unity application name, BepInEx core and no enabled mods. Keep Steam, LaunchPad, Workshop and world loading disabled. This test creates inactive components and supplies the one-frame device state normally set by the game's power and animation updates.

1. From the project directory, run `./Build.ps1` and `./verification/LunarNative/Prepare.ps1` to prepare the offline copy and compile both checks.
2. Run `./verification/LunarNative/Run.ps1` to start the tile and communications checks separately. Look for four passes followed by `PASS non-Miller control and complete` in `obj/NativeLunar/comms-result.txt`.

The test covers transmitter read/write, receiver power loss, powered uplink and downlink pairing in both directions, the receiver bytes in native join packets, disconnects, multiple uplinks and an unresolved save ID. It moves the downlink manually between launch and landing callbacks. It does not fly a rocket, join a server, or render the tracker.

For a live check, put a powered Rocket Data Uplink on a frame at each base. Select the same wired rocket downlink on both and confirm both local Rocket Motherboards show the avionics. Join another client after pairing, change the selected downlink and reconnect. In EVA, select a powered stationary beacon on the other body with the tracking cartridge. Expect the Moon approach distance or departure climb to give way to the normal beacon distance and arrow after transfer.
