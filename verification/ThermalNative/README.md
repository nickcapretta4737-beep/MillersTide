# Outdoor generation and Structure Thermodynamics

Tested with Stationeers build 27493365. The probe uses a separate headless game directory with a different Unity application name. It never opens a player save. Only the test assembly loads the external solver. No third-party assembly ships with Miller's Tide.

## Reproducing the regression

The probe mounts the blades at Y 31 m, first in a clear column and then at X −769, Z −769 under the lunar layer. A real terrain ray hits the underside of the Moon at Y 3104 (Y 2080 on the original layout). At 12 m/s the 0.3.1 control produced 500 W upright and 1,000 W large in the first column and 0 W on both in the second, with Structure Thermodynamics absent. Version 0.3.2 gives the same rated output in both columns. These coordinates describe the controlled test, not a known player base.

The runner tests each of the two pinned [upstream source revisions](https://github.com/trainchoo/StructureThermodynamics) against game assemblies. It applies their Harmony patches before the Miller wind hooks on the current layout and after the wind hooks on the legacy layout. The optional compatibility hooks attach after both in each case. It also tests standalone Miller. The exact Workshop DLL and a live multiplayer save were unavailable.

- Real turbine components, cable network checks and terrain queries use controlled wind inputs of 6, 12, 16.8 and 36 m/s at three temperatures. Vacuum at 60 m/s must yield zero. The test sets the wind inputs directly, without waiting for natural weather.
- Real gas mixtures, rooms and solver callbacks use predefined wall connections. The checks cover heat flow in both directions, orbit, vacuum, conservation, read-only debug output, host and client roles and a different-world control.
- A deliberately interrupted worker tests overlapping rebuilds and recovery. This is an injected failure, not a reproduction of a player crash.

## Running locally

From the MillerTides directory, build with `./Build.ps1` and prepare the isolated game with `./verification/LunarNative/Prepare.ps1`. Place a checkout of the upstream repository containing commits `7b53d28` and `83cdc93` in `obj/Thermo032/source`. Then run `./verification/ThermalNative/Prepare.ps1` and `./verification/ThermalNative/Run.ps1`. Add `-WithBaseline` if the original 0.3.1 Workshop build is available in dist. See `obj/NativeLunar/heat-*.txt` for individual results. Use `verification/WindPowerChecks` for independent shelter, pressure, obstruction, registry and weather tests.
