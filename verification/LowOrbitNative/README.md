# Low Orbit compatibility check

Stationeers 0.2.6435.27822, Steam public build 27463636, 17 December 2026. [RocketWerkz release announcement](https://steamcommunity.com/games/544550/announcements/detail/394791526213877874)

## Reproduction

Use a disposable, offline copy of the game. Use a separate LaunchPad SavePathOverride directory per run, a separate settings file, and an isolated Unity app name. Disable Steam, updates, server packs and Workshop discovery. Place the marker `local-offline-probe.txt` alongside the copied game executable. Compile Probe.cs separately using the references in `obj/compile.rsp`. Put the probe DLL beside the mod DLL **only in the disposable profile**. Load one edition per run. Launch the copy with `-batchmode -nographics -tide-orbit-probe -settingspath <isolated-file> -logFile <isolated-log>`. The check exits at the game data load event before creating a world.

The test establishes a Mars baseline, then alternates between Miller’s Tide and Mars 21 times with the same Rocket Manufactory and Electronics Printer. Compare the order of products with a control run without either edition. The log must contain one mod entrypoint for the selected edition, one probe entrypoint and `ORBIT_CHECK PASS complete`. Loading both editions is unsupported.

## Results

- The merged 0.3.0 Workshop package retained the unmodded order of all 43 Rocket Manufactory products. In all 21 selections the laser kit appeared once on Miller and stayed out of the Mars menu. The crew kits, connectors, microwave pylon and Forge checks passed. The offline update popup still logged the same exception as the stock control after the checks.

- The original 0.1.131 build requested the retired crew kit. During a forced refresh on switching worlds the game returned 86 entries for 43 recipes. The old menu hook set NeedsValidate during refresh, which immediately invoked another refresh.
- In isolated runs, the compatibility build 0.1.132 and Lunar Test 0.2.4 retained the control’s 43 products in the same order. All seven stock crew and orbital kits matched their original prices, construction targets and IC selections. Both connector variants returned the connector kit. The Tier Two Electronics Printer retained the Forge and microwave pylon.
- After the check exited, the offline client reported a null reference in GameManager.MajorUpdatePopup at offset 0x00005 in all three runs, including the control with no Miller’s Tide loaded. Steam was disabled and the native method expected a current PlayerCookie.
- The separate LunarNative check exercised both heights against the eight real terrain tiles, 972 floor samples per layout, all 25 arrival and return positions per layout and native Human and Shuttle pose updates. LunarTransitChecks simulates the pilot, crew, camera and obstruction cases. OrbitalClearanceChecks verifies the installed payload candidate method and custom terrain checks.
- Live flight, dedicated server replication and a full rocket launch and landing remain playtest items.

The separate 0.1.132 compatibility package supplied the crew and orbital clearance changes. The merged release uses the original Miller’s Tide plugin ID and Workshop handle.
