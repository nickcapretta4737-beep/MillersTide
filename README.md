# Miller's Tide

I don't ask for donations, and I don't want them. If you enjoy Miller's Tide, please give it a thumbs-up on Steam. It means a lot to me and helps other players find the mod.

[Play on Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3853645585) · [Compute Shaders on Steam](https://steamcommunity.com/sharedfiles/filedetails/?id=3859816054) · [Report a bug on Steam](https://steamcommunity.com/sharedfiles/filedetails/discussions/3853645585/) · [Build from source](#build)

**[Miller’s Tide 0.3.50](CHANGELOG.md)** adds a searchable Storm Lookup Table in Stationpedia. Look up a signed weather hash or open the [two-group IC10 controller](tools/WaveAndGaleDoors.ic10) to close one set of hangar doors for waves and another for waves or gales. See [Weather Station setup](#standard-weather-station) for device names and wiring.

**Compute Shaders is optional.** The [client add-on](client-compute/) adds adaptive shadows and color controls on any map starting with version 0.3.0. Miller's Tide 0.3.22+ and Spherical Worlds 0.3.2+ also support reflections, glowing wakes, underwater sunlight, moving cloud shadows and orbital detail. Both maps work without it. Leave it off dedicated servers.

For [setup and graphics options](client-compute/#installation), start with **Balanced**. Press **F8** to compare the same scene with standard graphics and **F9** to see FPS and active effects.

**Change hotkeys.** In LaunchPad, select **Miller's Tide → Mod Settings → Hotkeys**. Click a key and press its replacement. **Escape** cancels, and **Default** restores the original key. Assigning a key already in use in the same mod swaps the two actions. Each player’s choices save locally.

The map defaults to **Q / E** for zero-gravity roll, **C** for jetpack descent and **K** to board or leave a rocket. Hold **Alt** to use your normal hand actions. To change **F8 / F9**, select **Compute Shaders** and open its own **Hotkeys** section. The controls below use the default keys.

To report a bug, choose **Start a New Discussion** on Steam or leave a Workshop comment. Include the mod version, whether you were playing solo or on a server, and what you did just before it happened.

Miller's Tide is a custom Stationeers survival world inspired by the shallow ocean in *Interstellar*. The landing shelf sits above calm water. The rock benches reduce wave pressure with elevation and can block a crest from one direction. Gargantua's accretion disk and lensed arcs cross the sky along the same path as the world's daylight. The surface and distant clocks display the film's ratio of one surface hour to seven distant years. Both readouts use the game's saved elapsed play time.

The main menu opens on the Miller's Tide coast by default. Spray blows off the wave and moonlight moves across the swells. On the menu, quiet waves break about 10 to 14 seconds apart with soft lapping water between them. Choose **Classic** in the lower right to return to Mars, or **Miller's Tide** to bring back the night coast. Both menus keep your character and the usual game actions. Stationeers remembers your choice on this installation across restarts. Menu Lite temporarily hides the animated scene and the selector without changing that choice.

The menu uses a 3840 × 2160 panorama. It keeps its full texture quality on lower graphics settings and filters to your display resolution. The surf and spray still move independently.

## Miller’s Moon

Choose **Miller’s Moon** (`MillerTideMoon`) as the fixed start, or select it individually in Round Robin. For a flight from Miller, use a lunar launch mount or approach the globe by EVA or shuttle. The [Moon guide](MOON.md) covers navigation, supply drops, asteroid defenses, microwave pylons and return flights.

Back up your save before upgrading. Disable Lunar Test and any duplicate copies. Cancel any terrain reset prompt. Keep the same version on the server and every client.

## Environment

| Property | Starting values |
| --- | --- |
| Surface gravity | 12.75 m/s², about 1.3 Earth gravities |
| Surface temperature curve | Summer ranges from 10 to 150 °C. Midwinter ranges from −35 to −8 °C. The Dawn Gale holds the seasonal night temperature. |
| Surface pressure at the starting density | About 87.7 kPa at night and 131.0 kPa by day in summer. Pressure falls as the air cools. |
| Starting atmosphere by mole | 92.55% nitrogen, 2% oxygen, 0.2% steam, 3% carbon dioxide, 0.75% ozone, 0.5% hydrochloric acid, and 1% Pollutant |
| Oxygen partial pressure at the starting density | About 1.8 kPa at night and 2.6 kPa by day in summer |
| Map | 4,096 × 4,096 m, with a dry starter shelf at about 21 m and the calm sea at 18 m |
| Standard start | A Hardsuit, a Mk II lander, 60 steel frames, 150 steel sheets across the crates, six upright wind turbines, one Mk II oxygen tank and a 12 L water canister |
| Brutal start | Each player arrives with a bag of six cereal bars in the landing capsule and an Arc Welder with a charged large battery. The crate holds 30 steel frames, 60 steel sheets, an upright wind turbine kit, and a door kit with one iron sheet for a manual hatch. The human EVA suit includes a Smart Gas Canister of oxygen at 18 MPa and 10 °C. |
| Brutal Brutal on the islands | 20 steel frames, 40 steel sheets, one manual hatch kit with its iron sheet, one upright turbine, an APC, charger and production supplies. The Arc Welder starts at 75%. Humans have 12 MPa of oxygen at 10 °C. Human and Zrilian arrivals carry one full bottle each, with one extra per crate. Print your own Active Vent. No starting food or seeds. |
| Planetary ore | 12 metal and silicon vein definitions and four deep-mining regions in `MillerTideMineables.xml`. In older saves, remaining shelf cobalt becomes gold. Old ice and coal deposits keep their original types. New planetary terrain contains neither ice nor coal. |
| Orbital ice | 48 asteroids with nine ice varieties on each surface and three available from each Deep Miner. See the [asteroid field](#low-orbit-asteroid-field). |

The **Deep Miner Cartridge** shows the basin and ore mix at your position. Each basin yields 10 or 11 Dirty Ore per completed Deep Miner cycle, about every 100–119 seconds at full electric speed. Cobalt is available in all four basins, on orbital asteroids and through rocket surveys.

| Basin | Location | Cobalt | Other metals in the mix |
| --- | --- | ---: | --- |
| Iron | Landing shelf | 5% | 55% iron, 25% silicon, 15% copper |
| Sulphide | West | 10% | 55% copper, 35% nickel |
| Dense | East | 15% | 40% lead, 25% silver, 16% gold, 4% uranium |
| Cobalt | Outer shoal near X +670, Z +633 | 60% | 40% nickel |

The surface, subsurface, and deep deposits around the landing shelf contain no coal. On Normal, iron and silicon drop 3–5 pieces per mined block and copper drops 3–4, including on the orbital asteroids. In a Furnace, Advanced Furnace or Arc Furnace, each fresh unit of mineral ore releases its usual gas moles once as Pollutant. Furnace spills, splitting and merging stacks preserve how many units have already released their gas. Charcoal releases half its usual furnace gas. Each fresh unit of biomass still releases 8 mol of methane (Volatiles) and 4 mol of Pollutant before reactions. Coal, ice and gases already in the furnace are unchanged.

**Existing worlds.** New worlds use the 2% oxygen mix. Existing saves with planetary air data retain the previous oxygen and steam balance by default. To convert an older world, back it up and launch the host with `-MillerTideLowOxygen`. Load only the world you intend to convert, save it, then remove the flag before opening other saves. It applies to every older Miller world loaded by that host while the flag is present. The conversion persists after saving. Restore your backup to undo it.

The conversion replaces removed gas with nitrogen in planetary air and matching outdoor cells. Sealed rooms, pipes, tanks and outdoor pockets with a distinct mix keep their contents. Weather and condensation still change the mix over time. New seawater and wind changes apply to both new and existing worlds.

**Surviving the island Brutal Brutal start.** Build a small airtight shelter and charge the APC battery. Protect the turbine from the wave. Use the Autolathe and Arc Furnace to work toward a Hydraulic Pipe Bender, an Active Vent and oxygen filtration. Keep a safe place to drink and check the air before opening your helmet. After the first crest, search dry ground for potatoes and switchgrass hay. Use the Recycler and Centrifuge to recover biomass from hay, then process it in the Arc Furnace for charcoal. Feed the charcoal to a Water Purifier. For a group, Community gives each arrival a separate crate and emergency bottle. Nightfall keeps its previous water-only supplies. Moon arrivals retain their food, seeds and solar equipment.

## Choosing where and how to start

**Saltwater corrosion** is unchecked by default on the Miller’s Tide difficulty screen. Select it beside Start to enable wear on unsealed, exposed metal walls and frames. Dedicated hosts can add `-MillerTideCorrosion` when creating a world. The save remembers the choice. Older worlds default to off.

With corrosion enabled, 20 minutes of continuous seawater contact costs exposed iron 5% health and susceptible steel pieces 2.5%. Non-default paint cuts wear by 75%. Steel frames resist corrosion at every weld stage. Airtight, sheltered and terrain-locked pieces also stay protected.

The host chooses starting supplies and a location in **New World**. The default is **Standard (Miller's Tide)**. Choose **Standard Community (Miller's Tide)** for personal supplies. The same choice applies to both Brutal tiers. Game difficulty is set separately.

| Supplies | One set per world | One set per new player |
| --- | --- | --- |
| Standard | `MillerTideStandard` | `MillerTideStandardCommunity` |
| Brutal | `MillerTideBrutal` | `MillerTideBrutalCommunity` |
| Brutal Brutal | `MillerTideBrutalBrutal` | `MillerTideBrutalBrutalCommunity` |

**Brutal Brutal and Brutal Brutal Community** use [realistic electrolysis](#electrolyzer-output). At 3.6 kW you get just 0.27 mol of oxygen per minute per machine. Store a reserve before you rely on electrolysis.

Choose **Round Robin** (`MillerTideRoundRobin`) to assign first-time arrivals to the following islands in order. The sixth new player starts at Landing Shelf again. Reconnecting keeps your character. An ordinary respawn uses your saved island unless you have a custom spawn point. Neither event grants another full supply drop.

| Island | X, Z (m) | Height | Location ID |
| --- | --- | --- | --- |
| Landing Shelf | 0, 0 | 20.5 m | `MillerTideLandingShelf` |
| High Bench | 446, −278 | 70 m | `MillerTideHighBench` |
| Outer Ridge | −588, 305 | 56 m | `MillerTideOuterRidge` |
| Far Watch | −1330, −1280 | 22 m | `MillerTideFarWatch` |
| Last Light | 1320, 1330 | 27 m | `MillerTideLastLight` |

For groups spreading out across the islands, choose **Community** so supplies land with each player. With Round Robin and shared supplies, the island group's lander or crate stays at Landing Shelf. A fixed island keeps everyone together at the chosen site.

**Multiplayer wave protection** starts on each player's first arrival in a save. The green **WAVE IMMUNITY** timer at the top shows your remaining minutes and seconds. It disappears when the 10 planetary hours run out. On a 20-minute day it starts at **08:20**. Pausing stops the clock. Time away counts while the world advances. Saving, reconnecting or respawning preserves the remaining time. Updating an older save or welcoming another player grants existing players no extra time.

During that time the wave cannot hit or throw the new player, eject them from their capsule, or destroy their starting delivery. Protection follows the original items when unpacked. The shared lander, crate and starter printer use the first arrival's timer, including when that player picks Nightfall. Later Community drops have their own timers. Nearby players, structures you build, ordinary flooding, currents, storms and other hazards keep their normal rules.

**Nightfall** (`MillerTideNightfall`) is a fixed start for every tier. Select it in the starting location list to send all new arrivals to the asteroid farthest from the Endurance berth, about 2.06 km away. Endurance Rendezvous remains a waypoint.

With **Round Robin**, individual players can still pick **Nightfall asteroid + supplies** on the host's Start Conditions screen or before connecting on the Join Server screen. The choice leaves the next island turn open. An existing character keeps its location.

Nightfall arrivals get their own tier's Community supplies even in a shared world. Standard gets a loaded Mk II lander and the Brutal tiers get a loaded crate without loose wreckage. The capsule and cargo are placed 8 m apart. If mining or construction leaves no clear landing area, a fixed Nightfall start falls back to Landing Shelf and Round Robin uses the next island. Respawning follows the saved site and gives only the normal replacement kit. Custom spawn points still take priority.

For example, the dedicated server command `file start TideFresh MillerTide Normal MillerTideBrutalBrutalCommunity MillerTideRoundRobin` starts a new world named TideFresh using Normal game difficulty and water-only rations for each arrival. Use an unused save name.

**Upgrading an existing world** preserves its chosen start and supplies. Back up the world before upgrading. Far Watch and Last Light raise the seabed within about 210 × 140 m and 155 × 235 m of their centers on the X and Z axes respectively. Check those areas if you previously built underwater.

Standard Community packs an Autolathe kit and two iron sheets in each player's construction crate. Place it where you want it, weld it and finish it with the supplied cable and plastic. Shared Normal has one prewelded printer at the landing site.

## First day on Normal

Landing Shelf is the default. High Bench and Outer Ridge give more elevation. Far Watch and Last Light are about 3.7 km apart, each over 1.8 km from Landing Shelf. The nightly crest reaches all five sites.

1. Build a compact airtight shelter near your landing site before moving farther afield. The first crest arrives about **18 minutes 50 seconds** after world creation at default speed near the center of Landing Shelf. See the HUD for arrival at your location. A one-level room with a 2 × 2 interior takes about 15 steel frames, 30 steel sheets, and a door. Check the seal before relying on it.
2. Bring the oxygen tank and supplies inside. The yellow crate holds 60 steel frames and 144 steel sheets. Welding every frame airtight uses 120 sheets and leaves 24 for repairs. The khaki airlock crate includes four sheets for the doors and the station battery box includes two more, for 150 sheets total.
3. Keep the hard suit sealed until you can verify air temperature, oxygen and contaminants. The survival crate includes a portable AC with an empty coolant canister and a scrubber with hydrochloric acid, ozone and pollutant cartridges. Collect coolant for the AC. The Hydraulic Pipe Bender can print replacement filters.
4. The green hydroponics crate includes five switchgrass seeds, five soybean seeds and one packaged 12 L water canister. The lander carries no bulk water, liquid nitrogen or trader crate. Start collecting seawater early.
5. Find the prewelded **Starter Autolathe** near your landing site. Finish it with the starting cable, two plastic sheets, and a screwdriver, then power it to print iron sheets and other parts.

## Tidal pressure

The moon changes the crest each night. The weather station forecasts the local peak pressure at its height. The HUD shows the approaching tide and how far the sea has fallen.

| Moon | Crest | Peak pressure | Maximum withdrawal |
| --- | ---: | ---: | ---: |
| King Tide on a full or new moon | 300 m | 540 psi | 6 m |
| Other full or new | 210 m | 360 psi | 3.5 m |
| Crescent or gibbous | 180 m | 315 psi | 2.5 m |
| First or last quarter | 150 m | 270 psi | 1.5 m |

The first King Tide falls on night 20 or 24. After that, the wait is 16, 20 or 24 nights. The sea drops 6 m before a 300 m crest at up to 540 psi. The wake lasts about 24 seconds, twice as long as usual. Look for KING TIDE in the next forecast on your HUD or weather station. Your existing HASH("Wave") warning stays active until five seconds after the local wake. The world seed sets the dates on both new and existing saves. Read the forecast on a Tidal Weather Station or an outdoor Weather Station set to default or Wave.

The sea starts withdrawing 100 seconds before the local crest, reaches its lowest point 20 seconds before impact and returns in the last five seconds. Shallow intakes can run dry. In open water, currents pull toward the incoming wave and reverse in its wake. Swim across a strong current to find a gentler channel.

A foamy swell rolls along the base of the giant wave. Its far ends curve back and submerge along the horizon. The incoming crest still travels at 46 m/s.

**Structural leaks** apply even with corrosion off. When a closed exterior wall, door or frame reaches 50% damage and water reaches the exposed side, it can admit 6–30 L/s to a neighboring room cell. Follow the hiss to the jet spraying into the room. Hold a powered tablet with the Atmos Analyser cartridge in your active hand and aim at the leaking part to check remaining integrity and estimated litres per second. Repair the damage below 50% or wait for the outside water to recede. Pump out water already inside.

Damaged structures glow yellow. The display highlights up to 48 nearby parts within 12 m and clears after repair. Wrecks need rebuilding.

New worlds begin in early night, after the wake has cleared every island. You have the rest of the night and the following daylight to build. Loading a save, joining a server or respawning keeps the world's current time. The crest reaches Landing Shelf at sunset and alternates direction each evening.

In LaunchPad, open **Miller's Tide → Mod Settings → HUD → Storm timers → Move timers**. Drag the forecast, wave countdown or immunity timer in the preview. Release a panel to save its position on this PC. A red outline means the panels overlap. Choose **Reset layout** to restore the original positions.

The **WAVE IN** box counts down to the crest at your location in real minutes and seconds. It shows `--:--` while synchronizing with the server. With less than 90 seconds left, the box gently pulses red once every three seconds. The digits stay white. At impact the timer holds at zero and the pulse stops. **WAKE ENDS IN** counts down until the tail passes, then the timer switches to the next wave. Weather Station warning times and automatic door controls are unchanged.

Near the shore, surf comes from the direction of the breakers. A deeper roar builds up from the direction of the approaching crest and fades once the wake passes. Airtight shelter and submersion muffle both sounds. The camera begins to shake as the wave approaches, shakes hardest at the crest, and settles as the wake moves away. Airtight shelter dampens the motion.

When surrounding air pressure drops below 1 kPa, outside sounds keep their previous air volume for one second. This gives freshly dug terrain time to fill with air. If pressure stays low, thunder, surf and machinery fall silent until the air returns. Starting in vacuum is silent immediately. A pressurized suit alone won't restore outside sound. Suit warnings and interface sounds stay audible.

When your head goes underwater, a soft current and occasional bubbles mix with muffled world sounds. High frequencies fade further with depth and inside the surge. Flooded rooms still conduct sound even when all the air is gone. Sound clears gradually as you surface into air and cuts out immediately if you surface into vacuum.

An exposed solar panel or wind turbine below the crest is destroyed on contact. Exposed iron frames, stairs and solid ramps lose 50% of their maximum health per wave and 100% on a King Tide. One wave breaks any exposed, unsupported iron wall or iron wall-kit window. This includes Advanced Airtight Frames structural iron and its wall and window profiles. Broken panels let water through even if a wreck remains. Reinforced windows and completed reinforced walls and floors resist wave damage. Standard and wide airlocks, blast doors, hangar doors, manual hatches and manual floor hatches also resist wave damage. Close intact doors and hatches to block the crest. Composite walls and floors, ordinary glazing, and ordinary doors take pressure damage based on elevation, cover, and angle.

**Steel frames and closures.** Stock steel frames and the solid steel pieces in Advanced Airtight Frames survive regular waves and King Tides from placement. This covers supports, stairs, landings, solid ramps, roof wedges, arch fills, stair ceiling fillers and all end caps, including lit, unlit and older models. Welding controls the seal. Water and pressure still pass through open faces. Direct lightning protection still applies to steel frames, stairs and solid ramps.

**Concrete frames.** Every concrete frame shape from Advanced Airtight Frames is immune to wave damage from the moment you place it. Open faces still let water through. The separate concrete wall follows the usual wall rules.

**Double up padded windows.** Place a padded window on each side of the same grid face, facing opposite directions. Finish both panes with glass. Standard and thin versions work together. The wave leaves both panes undamaged. If one breaks or is removed, the other relies on its own protection again.

**Support walls and cladding.** Mount a wall or face panel directly against an intact full iron, steel or concrete frame. A full cube from Advanced Airtight Frames also works, including lit and unlit steel. Even an unwelded frame supports the wall. Weld it airtight to keep water out. A diagonal neighbor or a gap gives no support.

**Check thin panels.** An exposed, unsupported Advanced Airtight Frames steel wall, floor plate, thin roof or hollow shell loses **20 health points** per wave hit, even during a King Tide. A 10 MPa rating alone does not stop the hit. Brace the piece directly against an intact full frame. For long cladding, one frame against an occupied section supports the whole piece. If the brace breaks or you remove it, exposed panels can take damage again.

**Keep standard cables against an airtight frame.** An intact, fully sealed frame protects cable touching its outside face, edge or corner. A gap breaks that protection. The crest checks each cell along a straight run, so an exposed overhang can burn out the whole piece even if the other end is indoors. Keep the full run sheltered or use heavy cable for exposed sections. Heavy cable is exempt from this burnout rule.

Solid rock protects underground structures when it blocks the incoming wave. The host checks the first 32 m toward the crest against live terrain even when the terrain collider is missing. For longer tunnels, the route to the blocking rock also needs overhead cover. Open trenches and tunnel mouths facing the crest can still take the hit.

**Launch mounts.** Terrain touching the underside of the central 2 m grid cell anchors the mount against waves, including King Tides. Digging a gap beneath it removes that protection. The rocket, towers and trader pads still need their own shelter. A fully enclosed rock chamber can protect equipment even when the game has no room number for it. Check side passages as well as the wall facing the wave.

**Anchor iron in the rock.** Iron frames and iron wall kit pieces also resist a direct hit from the open side when solid terrain fills a full side or the top of their cell. Resting on dirt, touching a corner or standing under a high tunnel roof leaves exposed iron vulnerable. The host checks the terrain again each wave, so digging away the support can expose the iron.

Sharing a grid or stairwell with surface equipment does not transfer wave damage underground. A dry shaft below sea level needs a submerged path to the sea or actual floodwater for rapid flooding. Groundwater can still seep through exposed soil in underground rooms. Rock overhead and toward the crest also shelters loose items until floodwater reaches them. Exposed shutters can take damage even when closed.

**Trading in rain.** A powered pad with enough space can accept a trader during ordinary rain. This exception pauses for a Dawn Gale, an electrical superstorm, dense ocean fog and the local wave warning from 30 seconds before the crest through the wake. Runway traders keep their usual approach rules.

**Seal the trading hangar.** The crest destroys exposed landing pad centers, deck tiles and pad service connections. Runway thresholds, taxi tiles and approach waypoints survive, though you may need to reconnect them after losing a pad. A roof alone leaves the pad exposed. Bring the visiting shuttle inside and close the hangar doors before the wave arrives. The wave checks the shuttle at its own position, so you can lose an incoming trader while the pad stays safe. Losing a visitor ends the trade. This trader rule leaves player-operated cargo shuttles alone.

**Protect the whole rocket.** A direct crest hit on an exposed rocket section can destroy the entire connected craft, including installed equipment. This applies on the mount and during launch or landing below the crest. Rockets already in space are safe. Seal the hangar around the whole ship. Players released from crew seats can still take wave damage.

The crest checks launch gear separately. Exposed Launch Mounts, Rocket Launch Towers, attached access bridges and stairwells, umbilicals, Rocket Manufactories and Rocket Datalinks can all be lost. A Rocket Control Motherboard in an exposed computer can be destroyed too. A protected ship can survive the loss of its mount. Check that your return mount is still available before leaving orbit.

As the crest crosses a dig, it restores missing soil in two-metre strips up to the original surface. Player-added dirt stays intact and mined ore stays depleted. Place a frame in a tunnel to keep the covered passage and entrance open. The wave leaves a metre of clearance around occupied cells, including rooms, cables and pipes. It can fill an open pit above an intact tunnel roof.

The wave leaves four metres clear around players and keeps their path to the surface open. It checks again during the wake if a player moves away. The host also checks for fresh digging ahead of the crest. Once the wake passes, unfinished ground waits for the next wave. Dedicated hosts process up to 128 additions per frame with a four-millisecond budget. Other hosts process up to 16 with a one-millisecond budget. If more than 262,144 samples need checking, the host skips the pass and logs a warning so a partial survey cannot bury a tunnel.

Use the same version on the server and all clients. Each client reads the original soil colors from its terrain tiles when it joins and as the wave restores ground. Search the dedicated console or BepInEx log for `Dirt refill pass` to see how much soil was restored, protected or deferred.

The crest destroys exposed loose supplies and landing craft. Wave water entering a room can also destroy loose tools, ore and other supplies on the floor once it reaches them. Keep gear in a dry, sealed room or in your inventory.

Exposed lockers break and spill their inventory. The wave that broke the locker spares those drops, including packed boxes and loaded suits. Recover them before the next wave. Orange salvage lockers at dive sites stay intact.

Exposed body bags, boxes and crates lose their contents when the crest or wave flooding destroys them. Standard and Mk II crates on exposed mounts wash away too. The mount stays in place. Cleanup of a body bag still linked to a player waits for respawn.

The dark navy crest remains visible outside through windows as it passes. The waterline, wake and spray stay outside your sealed room and nearby sealed compartments. Swells pass over submerged roofs. The wave can enter through an exposed open door, an unfinished frame or a gap in a wall or roof. Water keeps flowing into connected rooms until you seal the opening or the wake passes. Submerged printers take repairable damage once per wave. After the wake passes, water drains where it has an outlet and can evaporate or remain in low areas. Water from new breaches can also collect in low spots.

**Stand clear of open doors during a wave.** Water enters each exposed opening as the crest reaches it. Watch for the foaming edge at the doorway or water pouring down from an open hatch. It travels through connected rooms at 138 m/s, covers a 10 m corridor in about 0.07 seconds and can knock you farther inside. Close interior doors before the wave arrives. Sealing a room traps any water already inside.

Outside the wave, water rushes toward the lower side, falls through open hatches and slows as levels even out. A submerged outlet can admit more seawater, so pump the room dry or wait until the outside water level falls.

**Seal the turbine bay.** Wave water entering through another room can destroy a wind turbine even if the outside crest misses it. The game checks the stand, body and rotor for active wave flooding. Water filling at least 65% of any sampled cell counts. Ordinary standing water after the wave does not trigger this check.

**Draining a raised tank.** Open a door at the edge or remove a wall frame above the floor. Water runs over the sill and falls onto the first deck, terrain or pool below. A floor opening drains straight down. Trace condensate comes along with the water. Close the door or rebuild the wall to stop the stream. The server checks up to 80 metres below the opening and clients draw up to 16 nearby waterfalls within 64 metres.

**Keep power distribution and atmospherics dry.** Direct contact with the crest or submersion in active wave flooding destroys both APC orientations, small, medium and large base transformers, and all six Kit (Atmospherics) builds. These include the air conditioner, gas filtration unit, electrolyzer, combustor, nitrolyzer and fermenter. Installed batteries and filters can be lost with the machine. Mount equipment on the dry side of a sealed wall or floor. Ordinary rain and standing water after the wake do not trigger this destruction rule.

**Close the Composite Roll Cover.** An intact, closed cover protects itself and everything that fits inside from the crest and active wave flooding. Mount APCs, small or medium transformers and IC housings on the roller side. Standard and reversed APCs can go in before or after the cover. If the cover is already in place, open it and aim at the backing plate. Installed chips and batteries stay in place. Large transformers need a dry room. The roller leaves the back of the plate and neighboring devices exposed. Protect every section of a cable run, since one exposed section can break the entire piece. Opening the cover while wave water is still entering removes its protection. Ordinary water can still short electrical connections after the wave.

**Shelter portable tanks and canisters.** The crest and active flooding can burst normal and smart gas and liquid canisters and Mk I and Mk II portable tanks, including those on exposed storage mounts or connectors. Pressurized vessels explode and vent their contents. Empty ones pop without blast damage. The wave skips canisters in player inventories and suits, as well as fixed pipe tanks.

**Get inside before the crest.** The wave wraps around walls and buildings. If you stand outside on the far side, you take the same hit as a player in the open at the same height. An airtight room, a closed crew module or a tunnel with solid rock overhead and toward the incoming wave protects you and your suit.

The crest lifts exposed players and carries them 80–96 m in its direction of travel when the path is clear, even if lightning has knocked them unconscious. Stronger hits carry farther. Solid obstacles can stop the throw. The suit HUD warns about high exterior pressure briefly on contact. The HARM Suit protects against direct wave damage but still lets the wave carry you. Each crest takes half of an exposed hard suit's maximum health and destroys a standard space suit.

The Mining Hub survives direct lightning strikes, the crest and wave flooding. Electrical trips can still interrupt its power.

The wave curves inward through the middle and rolls forward at the top. The air beneath the lip stays clear until water reaches your eyes. Inside the surge, dark blue-green water limits visibility to a few metres. As the wake clears, swimmers return to normal underwater visibility.

From inside a dry room, you can watch the waterline move across the windows. The ocean and flooded rooms obscure distant objects below that line. When the crest reaches the glass, the view darkens to a dense blue-green until the wave passes. Paired padded panes give the same view as a single window.

## Night sky

As the last color drains from the high clouds, a band of stars appears over the water. The opening night has a waxing gibbous moon. The moon is full on the night of the first crest, then wanes through gibbous, half and crescent to new moon. The eight-night cycle follows the world's sunset clock, including after a reload or late join.

After sunset the ocean turns deep navy. The stars and galactic band reflect in still pools and ripple across nearby swells. Moonlight brightens the shoreline and cloud banks and casts a silver path across the sea. Rain dims the view and the Dawn Gale hides the stars. Starlight provides a little outdoor light at new moon. Moon phase changes tide strength. Eclipses can reduce solar generation on Miller.

Above the atmosphere the stars, galactic band and moon remain visible from Endurance even when the islands below are in daylight. The moon follows the same phase throughout the flight.

## Power

Solar panels track the light from Gargantua's accretion disk. In summer, a panel produces up to 75% of its clear-sky peak on Vulcan. Alignment, shade, and damage still affect output. During ocean fog a surface panel that would normally produce 500 W gives just 50 W.

Both turbines use the gas pressure at the blades. Their overhead shelter checks reach 96 m, so the Moon and asteroids cannot block the wind. If you use [Structure Thermodynamics](https://steamcommunity.com/sharedfiles/filedetails/?id=3336803492), the host handles room heat transfer. The mod is optional and either load order works with the tested versions.

The compass shows the wind speed used by both types of turbine. Output follows the same curve in every weather condition. At 25 kPa or more, with full outdoor airflow, output varies linearly between the following speeds.

| Wind speed | Upright | Large |
| --- | ---: | ---: |
| 0 m/s | 0 W | 0 W |
| 6 m/s | 350 W | 875 W |
| 12 m/s | 500 W | 1,000 W |
| 16.8 m/s | 700 W | 1,400 W |
| 36 m/s | 800 W | 16,000 W |
| 60 m/s | 1,000 W | 20,000 W |

The six normal starter turbines together provide 2.1–2.7 kW on a clear night and 2.28–3 kW in full daylight at those conditions. Crosswinds through a dry bay still spin the blades at reduced speed. A direct crosswind preserves 60% of the aligned wind speed in the passage before other losses. The local speed fraction is cubed to scale power. Covered rotors get a 1.5× multiplier, capped at full output.

Outside fog and dead calms, coastal winds normally blow horizontally across the surface at 6–10 m/s at night and build to 7.2–12 m/s in daylight. The stronger daytime push makes flying with a jetpack harder. Gusts move loose items and carry the sea's ripples downwind. Sealed rooms and closed crew cabins shelter players and gear.

The wind compass in the top HUD points where the wind is blowing and uses the same bearings as the player compass. The prevailing wind turns at sunrise. The display follows the actual wind during rain and gales.

Rain strengthens the coastal wind by 40%, reaching about 8–14 m/s at night and 10–17 m/s in daylight. Turbines with outdoor airflow get a matching boost within their storm limits. Most bolts are distant backdrop lightning. Occasional strikes hit dry ground and exposed structures nearby. The view briefly shakes within 55 m of a nearby impact, with stronger shaking closer to the strike. One of four recorded thunder sounds follows, louder up close and muffled in sealed shelter.

Each nearby lightning strike has a 5% chance to hit an exposed player. That rises to 15% when you are on a high point above everything within 18 m. A direct hit applies 100% stun and recharges your suit and tool batteries.

Print a **Lightning Rod Kit** at the Autolathe for 2 g of steel. Use smart placement (C by default) or the manual rotation keys to turn, tilt and roll the 6 m mast. Smart placement looks for a matching cable first. Press C again to cycle through the other clear orientations. Leave three grid cells clear along the mast and keep the tip exposed to the sky. The preview arrow marks the cable socket at the base.

Weld the mast with 8 steel sheets. Use a screwdriver to install 10 regular cable coils and wire cutters to remove the wiring. A finished, intact rod with its tip exposed to the sky intercepts every direct strike within **25 m horizontally from its base**. It protects players, buildings and equipment during rain, Dawn Gales and electrical superstorms, even with no cable connected to the output.

Connect the socket to a battery input or another load. The first **five strikes per power grid** each supply 5 kW for one second, up to 25 kJ per continuous storm. All rods on that grid share the count and keep intercepting bolts after the fifth strike. Joining grids combines their counts. Rewiring or reloading a save preserves the count.

Every six to eight local days, the Weather Station gives two minutes of warning before a four-minute **Dawn Gale**. Outdoor air drops to the seasonal night temperature (10 °C with Seasons off) when the gale starts and follows the normal temperature cycle again when it ends. The wind compass turns amber and shows the current speed. Wind rises from 36 m/s to as much as 60 m/s. Exposed jetpack pilots get thrown up and downwind every 1.6–2.8 seconds, subject to their movement speed limit. Land before the gale hits. Sealed rooms, seats and submersion protect against the jetpack effect.

Use the warning to stow loose items and retract Large Extendable Radiators. During the four active minutes, Stationeers applies standard storm damage at the same 1× rate as a Mars dust storm. Exposed ordinary solar panels can take damage. Reinforced panels resist it. The game uses the world's difficulty setting for lander damage. Lightning rods protect against strikes, while storm damage follows the equipment's own exposure rules.

During the gale, low dark clouds race overhead. Branching lightning travels across the cloud deck, brightens again along the same path and fades over 2.6 seconds. Exposed turbines follow the game's storm power limits, including turbines in bays with a clear air path outdoors.

Gale lightning can strike every few seconds. For a large base, place enough rods to cover the entire roof. Exposed areas outside their reach can still catch fire.

The orange electrical crate includes six upright wind turbine kits and a station battery kit with the two steel sheets needed for assembly, plus a stack of 100 kW heavy cable. Put the battery and controls inside your shelter. Indoor turbines need a dry inlet and outlet on different sides of the bay. Place the blades between the openings and leave a wide, straight passage between them. A single open door yields zero power. Wind blowing across the openings, narrow passages, and long or winding paths give lower output. Close both ends before the crest. Solid east and west baffles can shield the bay from both wave directions. Give the electrolyzer a dedicated branch so it cannot drain the circuits that run shelter and life support. The portable generator releases hot exhaust into its surroundings. Run it in a protected, separately ventilated space.

### Tidal Weather Station and automatic Small Hangar Doors

Choose **Tidal Weather Station** from the Weather Station kit. Weld it with three plastic sheets and put it near the gates, indoors or outside on the planet. Use one station named `Tide Sensor` and name every Small Hangar Door piece `Tide Gate`. Connect power and data, switch the station on and put the housing, station and gates on the same data network. Load [TidalHangarDoors.ic10](tools/TidalHangarDoors.ic10) from the release's `Examples` folder. No pin assignments or siren are required.

The tidal variant only tracks the local wave. `Setting` is fixed at `HASH("Wave")`. `Time` counts down in seconds and stays at zero during the crest and wake. The station sets `Output` to 1 for a warning, an active wave or a fault. A missing forecast gives `Time` −1 and `Error` 1. Rain, fog and electrical storms cannot clear a wave warning.

| IC housing Setting | Gate action |
| --- | --- |
| 0 | Open. Motors switch off after every gate reports open and idle twice. |
| 1 | Power up and close at 30 seconds to the local crest. |
| 2 | Hold closed through the crest, wake and safety margin. |
| −1 | Close on missing, duplicate, offline or stalled sensor. |
| −2 | No matching gate on the data network. Check the names and wiring. |
| −3 | Keep closed until the countdown advances. |

Test in clear weather by turning **only the sensor** off. All gates should power up and close. Turn it back on and check that every gate opens fully before the motors switch off. Keep the housing and doors on backup power. A disconnected or unpowered gate cannot respond. Use separate networks or distinct names for distant bays.

### Standard Weather Station

Open **Weather Station → Storm lookup table** in Stationpedia or search for a signed number like `-1501978875` to find the Dawn Gale. Select an event for its IC10 comparison. **Storm IDs and IC10 hashes** explains warnings and filters. **IC10 door controls** shows how to add or remove a storm comparison. The six surface filters cover waves (including King Tide), Dawn Gale, electrical superstorm, rain, ocean fog and dead calm. Native snow can also appear on an unfiltered station. The Moon reports its hazards automatically.

For two Small Hangar Door groups, run [WaveAndGaleDoors.ic10](tools/WaveAndGaleDoors.ic10) with one standard outdoor station named `Tide Sensor` at `Setting 0`. Name the wave-only doors `Tide Gate` and the wave-and-gale doors `Storm Gate`. Motors turn off once every door in that group is open and idle. The IC housing shows 0 for clear, 1 for a wave, 2 for a gale and −1 while checking or on sensor failure. Keep all devices on the same data network with backup power. Use only one controller per group.

On the Moon, an outdoor standard station reports `HASH("MillerTideAsteroidShower")` or `HASH("MillerTideSolarStorm")` through `NextWeatherHash`. See [lunar alarms](MOON.md#lunar-alarms) for timing. The surface settings below apply on Miller.

Place a powered **Weather Station** outdoors near the bay and assign it to d0. A new station works with standard IC10 reads. For a previously filtered station, write `s d0 Setting 0` once to restore the default. See `Examples/WeatherStation.ic10`.

On Miller's Tide, Weather Stations cannot take damage or catch fire, even with the power off. Loading a world repairs damaged stations still in place. You can dismantle them as usual. Protect the supporting structure and wiring separately. A station still needs power to report the forecast.

| Mode | NextWeatherHash | NextWeatherEventTime |
| --- | --- | --- |
| 0 clear | 0 | 0 |
| 1 incoming | Event hash | Seconds until start |
| 2 active | Same event hash | 0 at the start, then negative elapsed seconds |

The default priority is wave, Dawn Gale, electrical superstorm, rain, then ocean fog or dead calm. The wave takes priority from 30 seconds before the local crest through the wake. Remaining weather then resumes on all three readings. Keep the station powered and outside, since an unavailable device can also return zeroes.

Existing bases can keep their standard Weather Station and IC10 scripts. With the default or Wave filter, a station already warning about a wave keeps reporting `HASH("Wave")` if the clock drops out. During the interruption, `Mode` reads 2 and `Time` reads -1. Keep gates closed until the signal recovers and the local wake clears. A station filtered to a different event still reports only that event.

On a standard 20-minute day, each 90 minutes of elapsed world time brings two three-minute banks of daytime fog and one two-minute electrical superstorm. Timing varies with the world seed. The HUD gives 45 seconds of warning for fog and 90 seconds for electrical storms. If a custom day leaves too little daylight for a full warning and fog bank, that bank is skipped.

**Prepare backup power before the fog arrives.** Wind drops to 0 m/s, both wind turbine sizes stop generating, and surface solar panels supply just 10% of their usual output. The warning itself does not reduce power. Fog thins with altitude. From a sealed room you can see the fog through exterior windows and glass doors while the air inside stays clear. Underwater visibility follows the water instead.

**Dead calm** can stop both wind turbines for 2–5 minutes, day or night. The HUD gives 60 seconds of warning and shows the expected duration. Solar generation follows normal lighting and weather. Reserve 30 kJ per 100 W of continuous load for five minutes. Each 90-minute cycle has one opportunity after minute 32, with timing and duration determined by the world seed. The event is skipped if the warning and outage cannot fit clear of the wave, fog, dawn gale and electrical storm. For a dedicated wind alarm during rain, set a separate outdoor Weather Station to the dead calm filter.

During an electrical superstorm, exposed powered equipment can trip off. Restore the On switch by hand or with IC10. Roofs and working lightning rods within 25 m protect equipment from direct electrical strikes. Weather Stations remain immune.

For independent alarms, assign a separate station to each pin you use. Run the matching lines once. The selection stays with the station across saves and server restarts.

```ic10
s d0 Setting HASH("Wave")
s d1 Setting HASH("Rain")
s d2 Setting HASH("MillerTideDawnGale")
s d3 Setting HASH("MillerTideSuperstorm")
s d4 Setting HASH("MillerTideOceanFog")
s d5 Setting HASH("MillerTideDeadCalm")
```

Each station reports only its event using the table above. During rain, d1 continues reporting rain even if d0 switches to the wave warning. When the wake clears, d0 returns to three zeroes. Read `Setting` for the configured hash or write `s d0 Setting 0` to restore default behavior on d0 alone. See `Examples/WeatherFilters.ic10`.

The included `Examples/TurbineShelter.ic10` script checks the wave hash on a default or wave station named `Tide Sensor` to control airlocks named `Tide Gate`. It keeps the bay open for gales. Keep the gates, station, and housing on the same data network with battery backup.

Default and wave stations also offer optional tide measurements. Read `Time` in real seconds for the local crest (`0` through the wake), `Horizontal` for its source bearing (`90` east or `270` west), and `Pressure` for the wave estimate in psi. These extra fields read `-1` when unavailable. Actual impact pressure depends on shielding and orientation.

**Upgrade warning** — Replace old scripts that decode alert bits from `Setting` before the next wave. For these standard station examples, name one outdoor station `Tide Sensor` and each exterior door `Tide Gate`. Run only one controller per gate. `Examples/WeatherDoorControl.ic10` uses an **unfiltered** station. It closes exterior doors and hangars for the local wave warning and the dawn gale. Rain alone leaves them open. `Examples/WaveDoors.ic10` closes only for waves. Both examples hold gates shut on missing or invalid readings. Label each Klaxon Speaker `Wave Horn` and wire it to the IC housing's data network. The optional `Output` signal on default and wave stations runs the horns for the entire map crossing, about 112 seconds normally and 124 seconds on a King Tide.

## Diving for salvage

Swim in open ocean between waves. The dive signal shows the name, compass bearing and distance to the nearest stocked orange locker within 600 m. Follow the bearing and swim through the open side of the ruin. Emptying a locker clears its signal. In multiplayer, the crew shares each locker.

Each starting island has a nearby outpost with steel sheets, heavy cable, solder and gold. The more distant research stations hold electronics, electrum, stellite glass and a small stack of stellite, astroloy or inconel.

Five larger sunken facilities each have three orange lockers. Follow the blue deck to the sample lab for electrum and advanced alloys, the yellow deck to engineering for stellite glass and solder, and the central white deck to the archive for electronics and gold. These sites are available at any time.

Look for two hydrothermal vents near each facility. Bubbles mark rising water that can lift a swimmer. Within five meters, the heated plume adds up to 110 °C to the temperature of seawater sampled by the tablet or collected with a liquid inlet or vacuum. Check the temperature before connecting to storage.

At night, look back as you swim to see the blue trail. Breaking waves and submerged equipment also stir the plankton. New moon and the night before full moon bring drifting blue-green blooms. The glow fades in daylight.

On a new or existing save, the host checks each location before placing a ruin. Occupied or altered sites are skipped. Once saved, skipped sites stay clear and looted sites stay looted. Back up your world before updating the host and clients.

## Seasons and coastal ice

**Seasons** starts checked next to saltwater corrosion on the difficulty screen. Each world remembers its selection. Existing worlds with no saved selection start with seasons enabled. Unchecking it keeps the previous daily temperatures and solar output.

Spring, summer, autumn and winter last 15 local days each. The calendar follows the planet's clock and resumes after a reload. The forecast shows the season, day and open sea temperature. In the last three days of autumn, charge batteries and check pipe heaters. As the disk dims, surface panels fall to 35% of summer output before fog and eclipse losses. Orbital and lunar panels keep their own rules.

Throughout the 15 days of winter, fresh outdoor air brings in no water vapor. Existing moisture clears as the air mixes. Local steam exhaust and spills can still form ice. In midwinter, snow replaces rain and the air stays below freezing all day. Sealed rooms, tanks and pipes use their own temperatures. Deep water holds heat, thermal vents stay warm and the tide continues.

**Frozen puddles** form a thin crust over still, freezing polluted water up to half a meter deep outdoors. Aim a powered mining drill at the ice and hold your usual Primary Action. Each hit yields up to five units of polluted water ice from the puddle. Release and press again to dig the ground beneath it. Draining or warming the water clears the crust. Bare soil resumes absorbing thawed water.

Outdoor freezing and drilling share a limit of two new stacks per atmosphere update. At 30 loose water ice stacks, collect or store some to make room. The game keeps existing stacks and leaves any remaining water in place.

When the HUD says **Coastal ice**, swim to the pale blue floes near each island. Aim with a pickaxe or powered mining drill and use Primary Action. The thin floes cannot hold your weight. Each gives five units of Sea Ice. Up to 15 floes per island are shared by all players each day. The incoming wave clears them. Fresh floes can form the next dawn while it stays cold. Each unit releases 24.75 mol of polluted water and 0.25 mol of clean water when melted or crushed.

### Dedicated server settings

In `BepInEx/config/local.millerstide.cfg`, use the following default to follow the world's setting.

```ini
[Server]
Seasons = true
```

Set `Seasons = false` and restart the server to disable seasons without changing the save. To force a setting on launch, use `-MillerTideSeasons` or `-MillerTideNoSeasons`. Launch flags take priority. If both appear, the last one wins. Clients follow the host.

## Ocean water and fuel

In a sealed base, only liquid in your own room affects movement. A fully flooded room gives you neutral buoyancy even if a doorway opens. Displaced air stops pushing you once the water reaches your knees. As you swim through a flooded doorway, the game holds off the air current for up to a second and eases ocean lift back in. Use the ascend and descend controls to swim vertically.

Water rushing through a breach during a wave can throw you at up to 18 m/s in the direction it enters your part of the room. This works around corners and in partly flooded rooms. The shove is horizontal and happens once per wave. A hard impact against an obstacle during a throw can crack a vulnerable suit. Ordinary swimming and standing on the floor do not trigger this extra damage.

While you are swimming, the handheld atmos analyzer shows water only. Away from vents the sea follows a slow 6–28 °C cycle. With Seasons off it follows the outdoor temperature. Point the tablet at a pipe or tank to see the liquid it actually holds.

Every 100 L of new seawater contains **1 L of Water and 99 L of Polluted Water**. This includes water caught from a wave. Check the mixture in a pipe or tank. Use liquid filtration to separate the small clean fraction or run a **Water Purifier** with charcoal to recover water from the polluted portion. Water already in storage keeps its contents and exchanges heat normally.

Fine dry sand covers the low landing shelf. The waterline darkens into damp sand, rippled silt shows under green shallows, and the larger islands transition to wet, dark brown soil inland. Open water has low blue swells. In coastal shallows the wave face steepens and its crest spills toward land. A thin foam wash runs up the beach and recedes between waves. Isolated inland pools stay still except for the expanding rings where raindrops land. Rain disappears from view as soon as you go underwater, including inside the wave. The renderer hides seawater beneath confirmed solid terrain and reveals it again where an excavation reaches sea level.

Before dawn, the eastern sky turns from blue to peach. Morning shadows soften as the sun rises toward midday. In late afternoon the light turns gold. At sunset the western edges of low cloud banks catch the light, and high cirrus holds a rosy glow into dusk. The swells reflect the changing sky. Rain thickens the lower cover, and lightning briefly illuminates both decks.

Look down through the shallows to see the sand and rocks below. The water looks darker toward the horizon. Swells meet sealed rooms at the walls. As you surface, the haze fades with the swell at eye level and the edges of nearby structures stay sharp. At night the stars and moonlight come back into view gradually.

Wading adds resistance as the water deepens. Each step lifts a boot and sends ripples and spray forward. With the jetpack off, use your usual movement controls to swim and Ascend and Descend to change depth. Swimmers tread water at rest and adjust their strokes and kicks to their speed through the water. Motion at the surface leaves a wake. Your head makes a splash as you surface, even in a flooded room. Buoyancy brings you back up in the ocean when you release the controls. Firing a jetpack underwater leaves a trail of bubbles.

Build a **Passive Liquid Inlet** below the average sea level at 18 m and connect it to a liquid pipe and storage. The Normal kit's Hydraulic Pipe Bender prints the inlet and pipes using iron and copper. Passive collection directly from the open sea runs at a quarter of the previous rate and keeps outdoor gas out of the line. Captured water, room drainage, powered pumps and the **Liquid Vacuum** retain their usual flow. Use the vacuum in inward mode in the shallows, then switch it to outward mode over a catch sump with a drain.

Sealing a flooded room traps the water on every flooded level. If the room crosses the calm waterline, the sea fills only the part below 18 m. A wave can also flood higher floors. Closing the last opening stops the surge, so you can start draining while the wave is still overhead. Opening an exterior door under the sea lets water back in.

Install a **Passive Liquid Inlet** at the lowest point and connect it to liquid storage. The game saves the remaining water with the room.

As water escapes through an opening or a working inlet, the current draws you and loose items toward it. The pull is strongest near a fast outflow and weakens over six connected wet cells. Closed doors, walls and dry cells break the current. You can still swim up against a downward pull.

**Water seepage** starts checked on the difficulty screen. New worlds and existing saves without a recorded choice start with it on. The setting only controls groundwater. Waves, structural leaks and direct ocean flooding still work with it off.

During play, the host can open F3 and use these commands. The next world save records the seepage setting.

| F3 or server console | Effect |
| --- | --- |
| `seepage` | Show the current setting. |
| `seepage off` | Stop groundwater without draining existing pools. |
| `seepage on` | Resume groundwater at the usual depth-dependent rates. |
| `clearroomwater` | Remove loose clean and polluted water from **all rooms** once on the next atmosphere update. |

Cleanup leaves outdoor water, stored water, pipes, other liquids and gases alone. Stop the source first if you want rooms to stay dry. On a dedicated server, run the same commands in its console. Authorized admins with Stationeers remote commands configured can use `serverrun seepage off` and `serverrun clearroomwater` in F3. The server console shows the result.

**Groundwater.** In an underground room, look for drips or a small upwelling where the floor or wall touches earth. The water is the same 99% polluted and 1% clean mix as the ocean. A dry tunnel alone cannot supply a rush of seawater. Opening a path to the ocean or letting in a wave can still flood a room quickly.

| Surface against soil | Starting rate per exposed room cell |
| --- | ---: |
| Intact, fully welded frame | 0 L/s |
| Unfinished frame | 0.5 L/s |
| Exposed earth | 1 L/s |
| Damaged welded frame | 0.1–2 L/s with increasing damage |

These are gameplay rates in world litres. The depth multiplier is 1× below 5 m, 2× from 5 m, 3× from 15 m and 5× from 30 m. The normal map floor is only 18 m below calm sea level. One cell with several exposed faces gets one dose. Rising water and trapped air pressure slow the flow. A pump can hold the water down while you weld or repair the frame. Drain any remaining water after the repair.

Exposed soil outdoors or in rooms above the water table still absorbs clean and polluted water. To collect water on dry land, use a solid floor, welded frames or closed hatches.

On built floors, warm, dry air can evaporate shallow puddles of clean or polluted water. The limit is 25 L or 0.5% of the atmosphere cell's capacity, whichever is smaller, measured in world litres. The water becomes steam and cools the room. In a sealed room the air can become saturated, and cooling humid air can make water condense again. Remove steam from the air to keep the floor dry, or use a **Liquid Vacuum** in inward mode for immediate cleanup. Flooded rooms with solid floors still need draining.

Passive Liquid Inlets stop collecting as pipe pressure approaches 20 kPa above the surrounding air pressure. They also stop at half the pipe pressure rating in high-pressure rooms. They leave at least 1% of the network empty and reserve at least 0.11 L for gas. If flow stops early, check for trapped gas or a full tank. Pumps, heating and freezing can still damage the line.

**Airlocks.** A standard or advanced airlock controller with a linked chamber gas sensor isolates floor inlet gas exchange while cycling with both doors closed. Liquid collection continues within the usual pipe limits. If pressure stalls, check for standing liquid evaporating in the chamber and for other open connections. A pipe outlet or an airlock run entirely by IC10 needs its own isolation.

### Pop-up Overflow

On Miller's Tide, hold the regular **Kit (Liquid Pipe)** and scroll to **Pop-up Overflow**. Aim at the empty cell beside an open liquid pipe. The elbow snaps to the pipe, including vertical runs. Use smart placement (C by default) and the wheel to cycle matching orientations, or use the normal turn, tilt and roll controls. Keep the green cap clear. It costs one pipe and needs no power or wiring. Use a wrench to recover the pipe.

The one-way cap spills excess liquid at **95% capacity**. A 20 L line opens at 19 L and settles at 18.9 L. The spill carries the original mix and heat.

The cap also vents gas above **1 MPa (1,000 kPa) of absolute pipe gas pressure**, even on an empty line. If both limits are exceeded, it spills liquid first and then checks whether gas still needs to escape. It checks again after pumps run, before the game checks for pressure damage. Point the outlet into open space. A pressurized room can equalize with the line above 1 MPa and stop the flow. Flooding can block relief, and freezing can still break pipes.

Leave space for the discharge and route hazardous fluids away from living areas. A blocked outlet, a full receiving cell or a sudden pressure spike can still leave the pipe under stress.

### Collecting water and generating power

For a simple reservoir, weld an airtight floor and sides and leave the top open to the sky. The wave fills the basin up to the lowest opening. Run a Passive Liquid Inlet from the bottom to a tank to collect the water after the wake.

For a covered catch chamber, build above the calm sea. Put a wave-facing airtight door above the chamber floor and keep the wall between the chamber and your base airtight. Run a Passive Liquid Inlet at the low point to a liquid tank. Open the intake a few seconds before the local crest and close it after the water comes in. Keep controls and power in a dry room. For an automated intake, read the tide-only `Time` and `Horizontal` fields and close the intake if either forecast is unavailable.

Print the **Tidal Backup Turbine Kit** at the Autolathe with 3 g steel and 1 g copper. Place it at least 2 m below the catch tank, weld it with four steel sheets, and finish it with four cable coils and wire cutters. Connect the raised tank to the blue inlet and wire the front output to a battery or load. Optionally add a Liquid Pipe Valve or a one-way valve facing the inlet. The turbine waits for its power network before drawing water. The impeller behind the bolted inspection port turns with the flow. Aim at the steel housing to see flow, gross power or the cause of a stoppage.

Keep the amber line at or below turbine height. Use a lower tank, Passive Liquid Drain, powered Active Liquid Outlet or powered liquid volume pump drawing away from the turbine. A pump needs startup power, a positive flow setting and a separate discharge pipe. A working Pop-up Overflow allows the return to fill to the valve's opening level. Backpressure reduces output. A full return stops the flow.

At 10 L/s with a clear return, one frame of drop gives about 153 W. Two frames (4 m) or more give the full 900 W before pump consumption. A 600 L supply lasts one minute at full flow. The turbine preserves the mix of clean and polluted water, so you can collect the outflow for purification.

### Electrolyzer output

Feed **clean liquid water** to the Electrolyzer and keep the shared gas outlet separate from breathable air. Use filters to separate hydrogen and oxygen. Every 2 mol of water yields 2 mol of hydrogen and 1 mol of oxygen. Polluted water, steam and other substances stay in the inlet. The machine adds gas at 20 °C and throttles as outlet pressure approaches 6 MPa. It idles at the limit and resumes as gas leaves the line.

| Starting supplies | Hydrogen per minute | Oxygen per minute |
| --- | ---: | ---: |
| Standard and Brutal, including Community | 58.49 mol | 29.25 mol |
| Brutal Brutal and Brutal Brutal Community | 0.541 mol | 0.271 mol |

These rates assume 20 °C feed water, 3.6 kW and 60 seconds of uninterrupted simulation. Standard and Brutal follow the stock gas production rate, including its response to inlet temperature. **Realistic electrolysis** uses the [DOE PEM system benchmark](https://www.energy.gov/cmei/fuels/technical-targets-proton-exchange-membrane-electrolysis) of 55 kWh per kg of hydrogen. Both rates release about 1.02 kW into surrounding air at full load, scaled down when water or outlet space runs low. In vacuum the machine adds no heat to the room.

The host uses the world's original start for every player, including on existing saves. Changing the landing site or general difficulty leaves the rate unchanged.

Stationeers uses its own mass values and combustion recipes. The corrected water cost applies only to electrolysis. Burning the mixed output can still yield three moles of steam for every two moles of water used.

### Gas Fuel Generator

The Gas Fuel Generator recovers **50% of the electricity used for electrolysis** with 20 °C feed water on every start. One electrolyzer supports 1.8 kW of continuous generation. With stored fuel or enough electrolyzers, the generator can reach its vanilla output of about **12.8 kW** on a 20 °C mix of two parts hydrogen to one part oxygen. Methane and other hydrogen-free fuels use vanilla rates. The portable generator keeps its own rules.

| Start, including Community | Electrolyzer draw | Generator output | Net power cost | Electrolyzer heat to room |
| --- | ---: | ---: | ---: | ---: |
| Standard or Brutal | 3,600 W | 1,800 W | 1,800 W | ~1,022 W |
| Brutal Brutal | 3,600 W | 1,800 W | 1,800 W | ~1,022 W |

**Size the exhaust for full flow.** With a stored supply at 20 °C the generator can burn about 7.11 times as much gas as one electrolyzer produces. On Standard and Brutal this means about 5.202 mol of fuel mix in and 5.202 mol of steam out every half second. Brutal Brutal uses 0.0481 mol in and out over the same interval. The exhaust leaves on the next tick. A short supply produces proportionally less power and steam.

These figures assume 20 °C water, normal tick timing, continuous operation and no fuel losses. They exclude cooling and filtration. A minute of production costs 216 kJ and returns 108 kJ. Stored hydrogen and oxygen use the same rate as freshly produced gas because the game tracks composition and temperature but does not record a fuel source.

**Room heating.** At full load the electrolyzer adds about 1,022 W to room air on every start. It sends hydrogen and oxygen into the shared pipe at 20 °C. Heating falls off below 6.3 kPa and stops in vacuum. The Gas Fuel Generator keeps the game's normal convection and exhaust behavior. Its exhaust can still heat the pipe, so plan cooling for the generator separately.

### Shore supplies

After the wake clears, look on dry ground and on exposed roofs and platforms within the crest's reach. Potatoes wash up one at a time. Ferns and switchgrass hay come in stacks of two to five. Each island has nine ground patches with 24 possible sites each. Every tide gives all six islands the same plan of three to five stacks per patch, with matching crops and quantities at different locations. Excavation, flooding and buildings can reduce actual drops. On dry ground, 7.5% of stacks are potatoes and 5% are ferns over many tides. On roofs and platforms, 15% are potatoes. The rest are switchgrass hay. The next crest sweeps away exposed forage left from the previous tide.

Look for an orange **Washed-Up Salvage** crate after the local wake recedes. The tide picks a different beach each night in each of the five landing regions. Crates carry small stacks of construction and repair supplies. Bring the crate or its contents into shelter before the next crest.

### Seaweed blooms

At the tenth sunrise and every ten planetary days after that, a notice at the top of the screen announces a seaweed bloom. Look offshore for green fronds with amber pods. Swim close, equip wire cutters in your active hand, aim at the seaweed and press **Primary Action**. Pick up the stack of 10 switchgrass that drops in front of you.

The bloom lasts until the next sunrise. Each of the six islands has 15 clumps, for a shared maximum of **150 switchgrass per island per bloom**. Harvested clumps stay gone across reconnects and save loads. The tide can temporarily uncover a bed, and buildings or terrain changes can block one. Blooms run independently of storm alerts, weather stations and washed-up supplies.

## Rocket expedition

Build your own **Launch Mount** on Miller before planning a rocket trip to the islands. Search for **Crew** at the **Tier One Rocket Manufactory**. Use the Crew Module kit to build a cabin and install a Crew Module Chair for each passenger. The electronics, cable connector and screen are separate kits. Search for **Orbital** for the Orbital Launch Mount and its payload.

This build uses the recipe list, costs and IC selections from Stationeers’ Low Orbit update. Use the same game build and mod version on the server and all clients. Orbital Launch Mount payloads check for custom terrain before deploying.

Miller’s Low Orbit spans **4,096 × 4,096 m** from Y 1,500 to 2,500 m, matching stock Mars. The Moon extends the flight ceiling to Y 3,800 m. The stock payload search stays in Low Orbit and skips the station and custom terrain.

**Survival flights.** Select the named launch mount in the chart. Crewed rockets can land at a completed, working regular or orbital mount at any height, including a regular mount built on an asteroid. A bare chart location still needs a mount, including Mann and Endurance. To open a route, fit an **Orbital Launch Mount Payload** in a **Payload Bay Large** on an uncrewed rocket. Fly it to the main chart destination, wait for it to stop, then use **Deploy**. Send the crew to the new named mount. A mount at one location cannot unlock another. Use the ordinary Low Orbit deployment for a new local site. Keep enough fuel for your return.

Hover over a primary destination for deployment instructions. This includes all nine named chart stops, regardless of their artwork. Choose the finished mount under **Low Orbit** above Miller. Surface mounts appear below Miller. Lunar mounts show a Moon icon. Hover over a mount or **Set Destination** to check for problems. Outside the Moon, older orbital deliveries that left an unfinished fitting need one steel sheet and a welding torch.

**Multiplayer troubleshooting.** Check that the selected rocket has powered avionics switched on and an intact departure mount. Each rocket should have its own paired downlink. If a click does nothing, look for `Miller's Tide rocket route rejected` in the server log at the time of the click. Include the message and a screenshot of the selected rocket and mount when reporting a problem.

**Creative flights.** With a route home, you can select chart stops directly. Chart travel is three times faster in Creative. Liftoff and touchdown keep their normal timing.

**Moon landing.** Choose **Moon • First landing**. The launch mount builds itself around your rocket on touchdown in Survival and Creative. If a rocket is already parked on an unfinished lunar mount, the host finishes it when loading the save. The mount keeps its name and destination code.

**Endurance** has an open berth at X 1, Y 2001, Z 1. Reach its walkway by EVA or shuttle, or build your own orbital mount. On old saves, the original mount is removed once clear of cargo, rockets and active routes. Move any parked rocket to a different mount before relying on a return flight. Player-built and renamed mounts remain.

**Exterior camera.** From a crew chair, hold your third-person control (Left Shift by default) and scroll down. Once outside, use the wheel to move between 10 and 30 m in 2 m steps. Hold the control and scroll up once more at 10 m to go back inside. Enable mouse-wheel zoom and close the seat display first. The camera follows the launch and approach until you move it yourself. Watch the altitude above the pad as the planet recedes on ascent and grows on re-entry. The cabin stays on the game's flight grid while the view follows the flight instruments. A brief fade covers the transfer to the destination.

**Spacewalks.** Select a stop as the final destination and wait for the rocket to come to rest. Seal your suit and check your oxygen, jetpack and propellant. Close the screen and press **K**. The exterior prompt shows your distance back to the crew module. Get within **6 m** with a clear path and press **K** to take an intact, empty seat. The host holds the rocket while crew who exited in orbit are still outside, online and alive in that session. Reboard before disconnecting or restarting the server. At a mount in zero gravity or on the Moon, K also works when the exit is clear. Use normal cabin controls on Miller's surface.

Miller's Tide Orbit leads to **Endurance Rendezvous**. Visit the station from a nearby mount or continue along either branch.

| Route from Endurance Rendezvous | What is there |
| --- | --- |
| Mann's Planet Orbit | Discover frozen nitrogen and carbon dioxide condensate. |
| Gargantua Slingshot | Take the transfer from Mann's orbit to Edmunds' orbit, or turn toward the outer debris to survey nickel, cobalt, and trace uranium. |
| Edmunds' Planet Orbit | Discover silicon-rich rock with iron and copper. |
| Gargantua-side Wormhole → Saturn-side Wormhole | A shorter flight leg representing the wormhole crossing. From the Saturn side, choose the Saturn Ring Survey or Cooper Station Approach. |
| Saturn Ring Survey and Cooper Station Approach | Survey metal fragments in the rings or salvage copper, silicon, and gold at the Cooper approach. |

Use a Rocket Scanner to discover prospecting sites and send an uncrewed Rocket Miner with storage to work them. The eight distant destinations each have a separate zero-gravity area within your save. Look for the site marker, fly out to explore and salvage the installation, then follow the crew module marker home. Mann has a satellite with long solar arrays. Dismantled equipment stays gone. The asteroids and Endurance remain in Miller’s low orbit. Only Miller and its Moon have playable planet surfaces.

The **Endurance Research Platform** in Miller's Low Orbit has a twelve-module ring with a smooth, clad hull around a pressurized central hub. The lower deck has an autolathe, electronics printer, hydraulic pipe bender, a wall computer, and storage. The upper deck has four bunks, a mess area, wall computers, and a view through the hub windows. Use the central shaft to move between decks. The original sealed room remains beside the berth as an auxiliary bay with gear and ore lockers.

Separate 4 kW Creative RTGs power the hub's workshop and life support. The cabin starts at 105 kPa and 20°C with 21% oxygen and 79% nitrogen. Follow the center spoke to the hub EVA door. To enter, close both doors, select **Outward** on the airlock vent, and switch it on to fill the chamber with cabin air. Once the pressure stabilizes, switch off the vent and open the habitat door. To leave, close both doors and run the vent **Inward** to return the chamber's air to the cabin. Once the chamber reads near vacuum, switch off the vent and open the EVA door. Wear a suit on the ring walkways and at the berth.

Land at your own orbital mount or park a Cargo Shuttle clear of the platform before attempting EVA. If the Cargo Shuttle’s standard exit is blocked in Miller’s low orbit, it can release a seated pilot into clear space once the shuttle is parked or its engine is off and it is nearly still. The same seat can be used to board again. High above the surface, the ocean stretches to a curved horizon. Look down from orbit to see the planet's island chains, shallow banks, and cloud systems under the current daylight.

## Low-orbit asteroid field

Near each asteroid, loose items and players experience about **0.05 g** (0.4905 m/s²). Gravity pulls straight down on landing shelves and bends toward the rock along the sides. It fades between 12 and 24 m beyond the original surface. Mining a tunnel doesn't move the field. Jump height is limited to about 2.5 m. Enclosed rooms and vehicles use their usual physics.

### Zero-gravity flight

In open space with a jetpack, steer with the mouse and hold **Q** to roll left or **E** to roll right. You keep the angle when you let go. **WASD** moves relative to the suit. **Space** thrusts up and **C** or the normal descend binding thrusts down. Propellant, speed limits and stabilization still work as usual.

Hold **Alt** before pressing **Q** or **E** for normal hand actions. Placement, menus and seats keep their normal controls. The suit levels when you enter gravity, including the local field near an asteroid.

### Mining

There are **48 physical asteroids** in low orbit. From the islands they appear at 18% of their full diameter. As you climb from 250 m to 1,000 m they gradually return to full size. Their positions, collision surfaces and ore deposits stay fixed.

Run `node ./tools/AsteroidAtlas.mjs` and open `dist/MillersTide-Asteroid-Atlas.html` to compare distances from Endurance. Filter by deep ore, ice variety or a Space Ice ingredient. Set **Ice source** to **Deep Miner** to find renewable supplies. Select a numbered rock to see its ore mix, deep ice choices and the exact X, Y, Z of each surface ice outcrop.

The four closest asteroids are within about 510 m of the berth. The table gives the center of each rock. Approach from above and leave room to brake.

| Asteroid | Center (X, Y, Z in metres) | Metal and silicon veins |
| --- | --- | --- |
| Foundry | 330, 1995, −115 | Iron, nickel, cobalt |
| Copperback | −295, 2020, −145 | Copper, gold, silver |
| Silica Ridge | 120, 1984, 355 | Silicon, iron, copper |
| Deepmetal | −390, 1990, 315 | Nickel, cobalt, lead, gold, uranium |

**Mine ice by hand.** Across the belt there are **69 ice varieties** and **506 outcrops**. Each rock has nine varieties on its upper half, including water ice, Oxite, Volatiles and Nitrice. Look underneath for extra Oxite and, on some rocks, Volatiles. Ordinary mining tools work on ice, exposed ore seams and deeper deposits.

The four familiar ice appearances also mark 27 kinds of Pure Ice and 38 Space Ice mixtures. An outcrop that looks like Oxite can yield pure oxygen, ozone or a mixture. Check the atlas for the actual contents. Space Ice recipes list moles per unit and any specified melting temperature. Previously excavated ground may be missing parts of an outcrop.

**Survey before you build.** Stand on a broad upper face and check your tablet with a Deep Miner Cartridge. The tablet and the miner's panel show the asteroid's name, the Dirty Ore mix and the three possible deep ice drops. All three also occur on the surface. The scanner looks down up to 10 m for a solid 2 × 2 m column at least 6 m thick. If the display reads **Open orbit**, move closer to the center of the rock. The dock and empty space have no deposit.

Both the electric and combustion Deep Miner drill to the middle of the local rock column. Leave solid rock under the bit. Bring power, oxygen and a return fuel reserve. Allow space for both outputs in the chute.

| Asteroid mining cycle | Output |
| --- | --- |
| 75% chance | 10 or 11 Dirty Ore with the mix shown on the tablet. |
| 25% chance | 3–5 units of one of the three listed ice varieties. Each is equally likely. |

The miner rolls once per completed cycle. Consecutive ice drops are possible. The four deep-mining basins on the planet still produce Dirty Ore every cycle.

The original 16 asteroids retain their coordinates and ore seams. Back up your save before upgrading. Use the same release on the host and every client.

## Local playtest

### Checking dedicated server delay

Starting with 0.3.30, search the dedicated server log for `Server timing over`. The first sample covers 30 seconds of active play. Later samples appear at most once every two minutes if the server completes under 85% of its target simulation ticks, goes over 250 ms between frames or detects a network backlog or elevated packet loss. Pausing interrupts a sample.

With a 500 ms tick target, expect about 60 ticks in 30 seconds. A much lower count means simulation is behind. A long frame gap can explain a brief hitch even with a normal tick count. Compare calm and wave samples. Map times cover selected tasks per frame, while room water shows total time in the map's post-mixing work across the sample. Garbage collections cover the whole process.

When available, the RocketNet snapshot shows the range of average pings across connections, highest packet loss over the last second, largest send queue and how many connections have more than 32 messages or at least 256 KiB waiting. The snapshot uses the game's counters at the end of the sample and omits player names. To check for a persistent backlog during a delay, run `network stats` twice a few seconds apart in the server console and compare `SENDQ`. The game lists RocketNet connections only.

### Checking frame rate

The client records a 10-second sample after about 20 seconds of active play and another when the wave’s wake clears your location. Look for `after wave` in the log. The sample reports frame times and separates wave impact, terrain refill and rendering costs. To measure a particular spot, open F3, enter `tideperf`, close the console and play there for ten seconds. Find the line with `FPS over` in the local game log. You can also enter `tideperf` again to see the last result and start another run. The 99th percentile gives the frame time that 99% of frames met or beat. The 90 FPS figure reports how often frames finished within 11.11 ms. Nothing is uploaded.

Compare the same view, resolution, weather and mod list. For 90 FPS, each frame has about 11.1 ms. The p95 value tells you how long 95% of frames took or less. GC counts garbage collections for the whole game. The CPU figures cover selected Miller’s Tide routines, including rendering setup. Other game work, background simulation and other mods can also affect frame times. GPU time appears only if Unity provides it.

For a busy base, stay in one spot and take two samples. Aim at the base first, then turn toward open water for the second sample. Compare draw calls and triangles for the whole scene when Unity provides them. Starting with 0.3.25, the client takes one extra ten-second sample per visit if FPS drops more than 20% for two seconds after a faster stretch. Look for `sustained drop` in the log. The `rocket services` figure measures the map's checks for expedition sites, parking, crew transfers and destination state. It excludes native rocket simulation and drawing. The wind figure covers the map’s airflow checks. The tidal turbine figure covers device feedback. Neither measures the full cost of drawing machines or running IC10 programs. A peak marks a single measured operation that took at least 1 ms. The optional graphics counts distinguish frames with an add-on connection from frames where the map received output. Both can be zero when using standard graphics.

For 0.3.27, update the server and clients together. The airflow message format changed. Check `Server wind` and `local rotor surveys` in the same report. After the first full survey arrives, clients should see server readings and zero local surveys. The host and single-player worlds calculate their own airflow.

The host sends a full set of readings when someone joins, when turbine locations or membership change, and every two seconds while turbines are present. Intermediate updates describe changes since that full set. A missed intermediate update cannot invalidate the next one. After 4.5 seconds without a complete update, clients resume local checks until a fresh set arrives. A server with more than 4,096 turbines uses local checks on each machine.

### Setup

Extract the package's `MillerTide` folder into your Stationeers `mods` folder. The typical Windows location is `Documents\My Games\Stationeers\mods`. Enable Miller's Tide in StationeersLaunchPad, then select **Miller's Tide** in **New World**. The package uses BepInEx and StationeersLaunchPad. In multiplayer, enable the same release on the host and each joining player's computer. Each player's game draws the ocean, crest, and Gargantua for its own camera.

Miller's Tide protects its Standard and Standard Community landers when Crashing Shuttle Start is enabled in the same profile.

A useful test base has an exposed panel and crate, comparable gear in a sealed room, and a generator behind east and west baffles. Compare damage from both directions and check whether a newly opened base, a shallow pit, and a built catch basin retain water after the crest. Try a submerged inlet and a separate fuel circuit. Then check a reload during the crest and a remote player's first-person view. These behaviors need in-game confirmation.

For a flight test, take a crewed rocket from a surface Launch Mount to Mann's Planet Orbit and back. Then test deploying an orbital mount, landing there, reaching Endurance by EVA, cycling the airlock, checking the planet view, and returning to the surface. With the Cargo Shuttle, test leaving and re-entering the pilot seat near the berth with the shuttle stationary. Save and reload once in orbit to check the route, dock, cabin atmosphere, and mined terrain.

## Build

The [Compute Shaders build](client-compute/#building-from-source) is separate. The map build needs no shader DLL.

To generate the four rocket destination textures for Mann, Edmunds, Saturn and the wormhole, run `node ./tools/DestinationSurfaces.mjs`. Add `--verify` to check existing textures without replacing them.

For the playable mod, subscribe on [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3853645585). This repository contains the C# source, XML definitions, IC10 examples, build tools and tests. Steam distributes the terrain, artwork, models and audio separately.

For a local build on Windows, use PowerShell 7, the .NET 10 SDK and a Stationeers installation with BepInEx 5.4 and [StationeersLaunchPad](https://github.com/StationeersLaunchPad/StationeersLaunchPad#installation), including LaunchPadBooster. The release tests also use Node.js.

```powershell
./Build.ps1
dotnet run --project ./tests/TideChecks.csproj -c Release
```

The build writes `Mod/MillersTide.dll` in this checkout. For full world verification and packaging, copy the matching Workshop release’s missing terrain, textures, models and audio into `Mod/GameData`, preserving the directory layout. Copy `About/Preview.png` and `About/thumb.png` from that release into `Workshop/` for Workshop packaging. Keep this checkout’s XML files and compiled DLL.

Run `./tools/TestRelease.ps1` for the automated regression and stress suites. Run `node ./tools/LunarTerrain.mjs` to compare the eight lunar tiles and ore layout with the generator.

Run `./Build.ps1` to compile against the installed Stationeers assemblies. Pass `-GamePath` if the game is installed elsewhere. Run `./Package.ps1` to check the world references and write the ZIP in `dist`. `./tools/VerifyWorld.ps1` validates definitions and starting cargo using the game's XML types. `node ./tools/BuildWorld.mjs` regenerates the original terrain and textures. Use `--deep-regions-only` for the deep-mining map, `--asteroids-only` for the orbital tiles, vein layout, ice definitions and deep profiles or `--verify` to check the generated terrain. `node ./tools/OrbitalStation.mjs --verify` checks that the station XML matches its authored layout. The schedule checks run with `dotnet run --project ./tests/TideChecks.csproj`. Run `node ./tools/AsteroidAtlas.mjs` to regenerate the standalone atlas after changing the field.

Run `./Package.ps1 -Workshop` to prepare the upload folder and release ZIP with the Workshop art. The handoff folder under `dist` contains the BBCode description, change notes, and publishing instructions alongside the `MillerTide` payload.

`node ./tools/ShorelineForage.mjs --verify` checks the forage sites against the authored coast.

`node ./tools/NightSky.mjs --verify` checks both generated textures. Add `--preview` to render the clear-sky and eight-phase studies in `dist`.

For the main menu, copy `TidalNight.png` from the matching 0.3.10 or later release. With the original remastered RGB source plate available, `node ./tools/MenuCoast.mjs path/to/TidalNightSource.png` bakes the 4K texture offline. Add `--verify` to compare it with the packaged art. The plate stays in the local art archive.
