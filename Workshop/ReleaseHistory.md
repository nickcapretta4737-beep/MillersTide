# Miller's Tide release history through 0.3.30

## 0.3.30 · Dedicated servers

- Check room boundaries for openings and reuse gas volume for puddle checks. Skip redundant wave damage checks.
- Survey each turbine once per quarter second. Share player position checks and send waterfall visuals only to nearby players.
- Search the dedicated server log for `Server timing over` after 30 seconds of play. Reports include simulation timing and available RocketNet ping, loss and queue data. Further reports during slowdowns appear at most every two minutes.

## 0.3.29 · Tidal Weather Station

- Choose the Tidal Weather Station from the Weather Station kit. Its wave-only countdown works inside sealed rooms and outdoors. It warns 30 seconds before local impact and holds through the wake.
- Added `Examples/TidalHangarDoors.ic10` for Small Hangar Doors. Name one tidal station `Tide Sensor` and each gate `Tide Gate`. It closes on loss of a valid signal and powers down the open gates only after their motors stop.
- Furnace spills and stack transfers keep track of processed mineral ore. Only fresh units release gas when smelted. Charcoal releases half its usual furnace gas. Biomass still produces methane.
- Update the server and clients together before building the new station.

## 0.3.28 · Trader landings in rain

- Allow traders to land during ordinary rain. The exception ends during a gale, electrical superstorm, dense ocean fog or the pad's local wave warning and wake. Normal power, pad size and runway requirements still apply.

## 0.3.27 · Wind farms and coastal bases

- Nearby turbines share more of the work of checking open doors. Multiplayer wind updates send only the readings that differ from the last full survey. Update the server and clients together.
- Reduced water checks around large bases. A door being sealed no longer lets water through a stale room connection.
- Reduced the cost of rendering breaking waves around rooms, glowing plankton and seabed vents.

## 0.3.26 · Multiplayer wind farms and flooded bases

- Share server airflow readings with clients and group nearby turbines for shelter checks. The tideperf command reports local surveys and frames using server wind.
- Let waves enter newly opened doors while room links update. Keep water trapped when the entrance closes.
- Reduce repeated work for settled floodwater, blocked drains, fog, windows and twilight lighting.

## 0.3.25 · Wind farm performance

- Move the forecast, wave countdown and immunity timer in Mod Settings → HUD → Storm timers. Drag each panel in the preview or reset the layout.
- Spread large wind farms over a quarter second. Check only the local 96 m shelter range and skip repeat terrain reads.
- Capture one ten-second performance sample per visit after a sustained FPS drop. The local log now shows rocket services separately.

## 0.3.24 · Busy bases and the departing wave

- Rebind zero-gravity roll, descent and the rocket boarding key in LaunchPad under Mod Settings → Hotkeys. Rocket prompts show your chosen key.
- Wind turbines share nearby airflow checks and skip steering updates when aligned. Weather stations do less work for IC10 reads. Power and signal timing stay the same.
- Reused window and room geometry for fog and flooding. Doors, shutters and water levels still update live. Skipped offscreen wave work after the wake clears.
- Rejoining resets failed graphics connections. The tideperf command now reports turbine and window costs, graphics activity and available draw counts.

## 0.3.23 · Rocket flights and wave performance

- The exterior camera follows your altitude through launch and re-entry. Watch Miller shrink below the rocket and fill the view again on descent.
- Crewed rockets can select working launch mounts at any height, including regular mounts built on asteroids.
- Reduced work after a wave for resting cargo, settled water, distant structures and spray behind the camera. The game logs a local frame sample after the wake clears.

## 0.3.22 · Optional graphics

- Optional Compute Shaders 0.2.0 adds ocean, sky, underwater and orbital effects. Press F8 to compare and F9 for performance details.
- The map and server run independently. No changes to saves or simulation.

## 0.3.21 · Rocket journeys and orbital bases

- Watch planets recede and approach as you fly. Creative chart travel runs at triple speed.
- Spacewalk at eight remote sites, including a salvageable satellite near Mann.
- Survival crews need an orbital mount at every space stop, including Endurance. Send an uncrewed rocket with an Orbital Launch Mount Payload and deploy it there first.
- On the Moon, follow the glowing outline to the starter fitting. Weld it before leaving in Survival. Creative finishes it at touchdown.

## 0.3.20 · Water and sky performance

- Reduced the work of drawing flooded windows, moving water, ocean shorelines and clouds.
- The `tideperf` command now reports the 99th percentile frame time and the share of frames that meet the 90 FPS target.

## 0.3.19 · Rocket views and spacewalks

- Hold Left Shift and scroll out from a crew seat. The exterior view follows the rocket from the pad through landing. Scroll to zoom between 10 and 30 m.
- Press K to leave a stopped rocket in orbit. Get within 6 m of the crew module with a clear path and press K to board a free seat.
- Orbital stops bring you near real asteroids or the Endurance. Look out at Mann, Edmunds, Saturn, the wormhole and Gargantua from the rocket or your suit.

## 0.3.18 · Soil absorption and gas relief

- Let exposed ground absorb clean and polluted water inside and outside. Built floors, welded frames and closed hatches still hold water.
- Stop waterfalls at the first exposed soil and skip wave pool searches over dirt. Other liquids, steam, pipes and stored water keep their normal behavior.
- The Pop-up Overflow vents gas above 1 MPa of absolute line pressure, regardless of liquid level. The liquid threshold stays at 95%. A pressurized outlet can limit relief.

## 0.3.17 · Smoother coastlines and busy bases

- Reuse shoreline surveys as the tide moves. Still pools, dry windows and distant spray take less work to draw.
- Reduce repeated flood and drainage checks in large bases.
- Type `tideperf` in the F3 console to sample ten seconds of local performance.

## 0.3.16 · Pop-up Overflow

- Snap to open liquid pipes on all six sides. Use the usual pipe rotation and smart placement controls.
- Spill at 95% capacity and check again after pumps run, before pressure damage. A clear outlet can discharge more than 20 L at once.

## 0.3.15 · Lightning protection and terrain refill

- Rods intercept every bolt within 25 m, even in gales. Each grid collects up to five strikes per storm for 25 kJ total.
- Waves restore more exposed ground near builds and tunnels, check fresh digs and retry once players move clear.

## 0.3.14 · Faster floods and stronger waves

- Wave hits carry players 80–96 m in the open. Breaches push horizontally at up to 18 m/s.
- Water moves three times as fast between blocks and through doors.
- Wading follows each step with ripples and spray across shorelines and doorways.

## 0.3.13 · Wave impacts and spray

- Spray follows the curved wave front in either direction and stays aligned as you turn.
- Wave knockback starts on contact and continues while a player is unconscious. A breach can throw players in the direction the water enters their cell, even around corners and in partly flooded rooms.
- The Mining Hub survives direct lightning strikes, the crest and wave flooding. Electrical trips can still interrupt power.
- Return borrowed sounds to the game before deleting world objects on map exit. This prevents a fading sound from losing its audio source during cleanup.

## 0.3.12 · Breaking waves, swimming and Pop-up Overflow

- A low swell rolls along the foot of the giant wave with a band of broken foam. Both ends curve back and sink into the horizon.
- Swimmers tread water and reach, pull and kick in time with their movement through the water. Swimming leaves a wake, with a splash as your head breaks the surface in the ocean or a flooded room.
- Water draining through openings and passive inlets pulls swimmers and loose gear toward the outlet. Closed barriers and dry cells stop the pull.
- Added an unpowered, one-way overflow to the standard liquid pipe kit on Miller's Tide. Its green lid lifts when liquid spills and reseats afterward. One pipe builds the elbow and dismantling returns it.
- The valve spills liquid with 0.11 L of headspace left and vents gas above a 4.80 MPa pressure difference. Each release preserves the mixture and its heat.
- Passive Liquid Inlets limit intake as backpressure builds, including in ocean lines with trapped gas.
- Crossing a flooded doorway briefly blocks the displaced air that could launch a swimmer. Incoming waves give a stronger horizontal shove. A hard collision during a throw can crack a suit.
- The Tidal Backup Turbine accepts a working pop-up on the return line. Other returns keep their existing fill limit.

## 0.3.11 · Swimming in flooded rooms

- Swimmers in flooded bases keep neutral buoyancy when an opening breaks the room seal. Displaced air no longer throws them upward. An incoming wave can still knock them deeper inside.
- Wave water reaches each exposed door at its own time and advances through connected passages at 46 m/s. The foam and camera follow the moving edge even when liquid updates arrive in batches. Floods through overhead hatches are visible from below.
- Slower currents enter through submerged doors and between rooms. The underwater sound and fog follow the visible waterline.

## 0.3.10 · Sharper main menu

- Remastered the coast for a 3840 × 2160 backdrop and doubled the foam texture resolution on each axis.
- The menu keeps its full texture detail even when you turn down world textures. The camera still filters the background to your screen size.

## 0.3.9 · Wave flooding

- Wave water now moves through open passages at 46 m/s. A foam crest and wake follow the flow around corners. The underwater view changes as the front reaches you.
- Wind turbines caught in active wave flooding now break even inside a building. The stand, body and rotor are checked separately.
- Reduced repeated work on cloud and star rendering, spray, surf, windows, waterfalls and liquid redistribution. Nearby multiplayer clients receive the timing and direction of incoming water.
- Added links to the source code and Steam bug discussions.

## 0.3.8 · Continuous waterfalls

- Fixed intermittent drainage when Stationeers creates outdoor air cells between flow checks. The host now checks new cells as soon as the stream reaches them.
- Water in free fall no longer blocks or shortens a waterfall. The stream carries it to the receiving pool, ground or deck. Closing the outlet still stops discharge immediately.

## 0.3.7 · Waterfalls from raised tanks

- Removing a wall frame or opening a raised door now lets water spill over the edge into dry air. A hole in the floor drains straight down. Water lands on the first pool or solid surface along the open path.
- Falling water forms a curved sheet with moving streaks, spray and foam. Multiplayer clients receive the stream locations from the host.
- Trace condensate travels with the clean and polluted water instead of blocking the outlet. Repeated flow checks keep the tank feeding the opening as it drains.
- A spreading pool wets new ground while it has enough depth. Active outlets keep draining when many other parts of the map are wet.

## 0.3.6 · Floodwater and doorways

- Clean and polluted floodwater rush through open doors and down open drops. The flow eases as the water levels converge. Displaced air returns through the opening.
- The ocean fills connected rooms from the opening inward. A wave can cover up to four new two-metre cells per half-second along an open path. Finishing a weld or closing a door cuts off that path.
- A player directly in the incoming wave stream can get one horizontal shove of up to 5 m/s per wave. Arrival protection still applies.
- Moving fronts, smoother changes in depth and short foamy cascades show the direction of flow. Standing water stays still.
- The wave now checks unwelded frames first and resumes its search for other gaps where the previous sweep stopped.

## 0.3.5 · Frame support and wave damage

- Steel frames, stairs and stair landings resist wave damage at every build stage, including lit and unlit variants. Open faces still pass water.
- Thin Airtight Frames panels can take damage despite their high gas pressure ratings. Reinforced shells and paired padded windows retain protection.
- Intact full iron, steel and concrete frames support walls and cladding. Exposed cladding now takes wave damage. Multi-cell cladding checks for support along its entire footprint.

## 0.3.4 · Player-built launch sites

- Miller no longer spawns a beach Launch Mount or its four welded supports. Build a surface mount before flying a rocket back to the islands.
- Existing mounts and the Moon’s first-landing site are preserved. A player-built mount at an old beach site follows normal construction rules.

## 0.3.3 · Waves and steel frames

- The wave now draws over Gargantua wherever the two overlap, including at the horizon.
- Steel frames from the base game and Advanced Airtight Frames resist wave damage and optional saltwater corrosion from placement. Existing wear is unchanged.
- Water and wave pressure can still pass through open faces. The flooding check now catches unwelded openings in shelters built without extra edge and corner blocks.

## 0.3.2 · Wind power and Structure Thermodynamics

- A terrain ray could hit the Moon or an asteroid and stop exposed turbines. Both overhead checks now use the same 96 m range. The power curve is unchanged.
- Turbines use gas pressure at the blades. A failed rotor sample retries independently at the next quarter-second check. Reopening a world refreshes the turbine list.
- Structure Thermodynamics remains optional. On Miller's Tide the host applies heat transfer, clients can inspect it with F8, and the mod prevents overlapping room scans.

## 0.3.1 · Low Orbit and Endurance

- Endurance keeps its full ring, EVA walkway and habitat. New stations have no launch mount. The original fitting on an older station is removed when clear of rockets, inventory and active routes. Player-built or renamed mounts stay in place.
- Orbital payloads avoid the station and solid terrain. Rocket flight paths account for the underside of the Moon.
- Miller retains the stock Low Orbit footprint and deployment region, all 48 asteroids and extra flight space for the Moon.

## 0.3.0 · Miller’s Moon

- The Moon and the islands now run in one release. Back up your world, disable Lunar Test and enable Miller’s Tide. Use the same version on the host and every client. If the game asks to reset terrain, cancel and check your files.
- Start on the Moon, opt in during Round Robin or fly there. Both lunar Brutal starts include food, water and seeds.
- Build in 0.165 g across a 2,000 × 2,000 m lunar surface. Mine polar ice, coal and temporary cobalt deposits from asteroid impacts.
- Watch for solar storms and showers. Lunar Defense Lasers intercept rocks threatening your buildings. Buried frames stay protected.
- Fly between bases, complete first-landing mounts and send cargo using the [Moon] bay label. Share power and eight logic channels with microwave pylons. Monitor a rocket from both bases.
- Reduced repeated terrain scans, wave clipping work, sky mesh uploads and checks for buildings and lasers during asteroid showers.
- See MOON.md for the flight guide and upgrade notes.

## 0.1.132

- Use the native Low Orbit crew and mount recipes and preserve printer order.
- Avoid asteroid terrain during orbital mount deployment.

## 0.1.131

- Concrete frames from Advanced Airtight Frames are immune to wave damage at every build stage.

## 0.1.130

- The wave, wake and spray stay outside sealed rooms, even at window seams. Low swells stay above submerged roofs. Real floods remain visible.

## 0.1.129

- Waves, wind and other outside sounds keep playing through pressure drops shorter than one second while you dig.

## 0.1.128

- Ocean fog now shows through exterior windows and doorways while the air inside stays clear. Closed shutters block the view.

## 0.1.127

- Flooded rooms no longer push you to the ceiling. Water across sealed walls and floors cannot lift you. Obstacles no longer prolong wave lift.

## 0.1.126

- Every tenth sunrise, cut seaweed with wire cutters before the next dawn for 10 switchgrass per clump. All players share 150 per island per bloom across save loads.

## 0.1.125

- The green WAVE IMMUNITY countdown at the top shows your own remaining minutes and seconds. Only first-time multiplayer arrivals qualify. Existing players get no new protection when someone lands or the mod updates.

## 0.1.124

- The wave now hits players standing outside behind buildings from either direction. Sealed rooms, closed crew modules and tunnels with rock overhead and toward the wave still give shelter.

## 0.1.123

- New multiplayer arrivals, landers and starter gear get 10 planetary hours of wave protection. Rejoining, respawning or reloading keeps the remaining time.

## 0.1.122

- Underwater fog follows the edges of structures without bending or blurring them. The sea now reaches the walls of sealed rooms without leaving gaps as you move.

## 0.1.121

- Standard and reversed APCs can share a Composite Roll Cover in either build order. Mount the APC on the roller side and close the cover before the wave.

## 0.1.120

- A dedicated WAVE IN box counts down to the crest at your location. Under 90 seconds, the box gently pulses red every three seconds. The digits stay white. At impact the timer holds at zero, then counts down until the wake clears.

## 0.1.119

- Medium liquid radiators wait for both sides to accept water before exchanging it. Repeated mixing now keeps the same total water and heat.
- Point at either medium liquid model to see liquid water in its chamber and connected pipes, plus total water including steam. A loop connected at both ends counts once.

## 0.1.118

- Dawn Gales now apply standard storm damage to exposed gear, solar panels and extended radiators.

## 0.1.117

- Close an intact Composite Roll Cover to protect the cover and everything that fits inside from the crest and wave flooding. This includes APCs, small and medium transformers, IC housings, chips and wiring.
- Equipment on the back or beyond the opening stays exposed. An uncovered section can still burn out a whole cable run.

## 0.1.116

- A dry mine with a stairwell to the surface no longer counts as a source of seawater for leaks or optional corrosion. The host checks for submerged openings to the sea and water in contact with the structure.
- Rock overhead and toward the wave protects loose gear until floodwater reaches it. Thin rock ceilings count as cover, and orbital asteroids no longer count as roofs over long tunnels.
- Checked iron frames three, four, eight, nine and ten levels down on the same grid as surface equipment. Opening a tunnel toward the crest exposes that level. Exposed shutters still take damage even when closed.

## 0.1.115

- The eight-night moon cycle sets crest height and peak pressure. Full and new moons reach 210 m and 360 psi. Half moons reach 150 m and 270 psi. Other nights reach 180 m and 315 psi.
- The sea starts retreating 100 seconds before the local crest. Watch the HUD for the drop and expect reversing currents.
- Exterior walls, frames and doors can leak from 50% damage. Repair the seal before draining the room.
- Saltwater corrosion is optional and off by default. Select it at world creation or use -MillerTideCorrosion on a new dedicated world. Paint cuts wear by 75%.
- Weather Stations can warn of dense ocean fog and electrical superstorms. Protect switchable equipment with roofs or lightning rods. Local wave warnings still take priority.
- Explore five new sunken labs, each with three shared salvage lockers. Ten vents heat collected water and lift swimmers. Glowing plankton bloom at new moon and the night before full moon.
- Back up existing saves and update the host and clients together.

## 0.1.114

- Iron frames and iron wall kit pieces resist wave damage when an entire side or the top is embedded in solid terrain. Exposed iron resting on the ground remains vulnerable.

## 0.1.113

- Fixed wave damage through thin rock when the host has no terrain collider. The crest checks nearby ground for fresh digs and repairs. Open tunnel mouths remain exposed.

## 0.1.112

- The start screen has quieter surf with 10 to 14 seconds between breakers.
- Below 1 kPa, outside sounds fall silent. Underwater currents and bubbles accompany stronger muffling at depth and inside waves.
- Water clouds windows up to the waterline. The passing crest turns the glass dark blue-green.
- Deep mining now varies by basin. Iron yields iron, silicon, copper and 5% cobalt. Sulphide yields copper, nickel and 10% cobalt. Dense yields lead, silver, gold, uranium and 15% cobalt. Cobalt yields 60% cobalt plus nickel.

## 0.1.111

- Clouds crossing Gargantua cast moving shadows on terrain, roofs and walls. Solar output is unchanged.
- Water reflections fade beyond 14 m and disappear within 24 m. Reflected stars follow the water's update rate as you walk.

## 0.1.110

- The night sea turns navy and reflects the stars. Rain leaves rings on still water and disappears underwater.
- All six start names now show Miller's Tide. Standard remains the default.
- The curling wave throws exposed players at least 60 m on a clear path. Murky water cuts visibility to a few metres inside the surge.
- Waves destroy loose gear, boxes, crates and body bags with their contents. Bag cleanup waits for respawn.
- Lockers break and spill their contents, which survive that wave.
- Joining clients can restore soil after a wave even when the server sends no starting preset.

## 0.1.109

- Swim offshore to find ten flooded outposts and research stations. Follow the dive signal within 600 m to a stocked orange locker. Salvage is shared and never restocks. Existing saves skip occupied or altered sites.
- At night, blue plankton light up in swimmers' wakes, breaking surf and around submerged equipment.

## 0.1.108

- Two finished padded windows fitted back to back on one face survive the wave. Standard and thin panes can be mixed.
- An intact full steel frame protects a wall directly against it from wave damage. Weld the frame airtight to protect the frame itself.

## 0.1.107

- Weather Stations on Miller's Tide are immune to damage and fire. Loading the world repairs stations still in place.

## 0.1.106

- Clearer shallows and longer underwater visibility. Haze, blur and moonlight fade smoothly as you surface.

## 0.1.105

- New worlds start at night, about 18m 50s before the first crest at Landing Shelf. Existing saves keep their clocks.

## 0.1.104

- Fixed the black circle around the reticle in orbit.
- Choose Nightfall on any difficulty or in Round Robin. New arrivals get a personal supply drop.

## 0.1.103

- The animated coast is the default. The lower-right selector saves Miller's Tide or Classic locally. Menu Lite still works.
- Round Robin adds Nightfall, farthest from Endurance. The host checks terrain and pod and supply clearance. Island order stays the same.
- All 48 asteroids have 5% Earth gravity, fading to zero from 12 to 24 m. Jumps stay low.
- In zero-g, roll with Q/E, steer with the mouse, thrust with WASD and rise or descend with Space/C. Left Ctrl also descends. Hold Alt for Q/E hand actions.

## 0.1.102

- Mine 506 ice clusters across 48 asteroids. Each asteroid has the four familiar ices and five other varieties. The belt includes 27 pure ices and 38 Space Ice mixtures.
- Three local ice varieties appear on each asteroid's Deep Miner Cartridge and miner panel. Both Deep Miner types have a 25% chance per batch to produce 3–5 units of one of those ices. Other batches keep the asteroid's Dirty Ore mix.
- A direct wave hit destroys an exposed rocket and its installed parts. Protect rockets, launch gear and the Rocket Manufactory inside a sealed hangar. Trader runways, taxiways and waypoints survive.
- Cables touching the exposed faces, edges or corners of an intact airtight frame survive the crest. Unsupported sections are still vulnerable.

## 0.1.101

- Shallow puddles of polluted and clean water on Miller's Tide can evaporate into steam in warm, dry air. Evaporation cools the room. Water can condense again if the air becomes saturated.
- This applies to at most 25 L and 0.5% of each world cell's capacity. Floods, pipes, tanks and spacecraft keep their usual behavior.

## 0.1.100

- Fixed repeated suit leak effect errors after joining Miller's Tide. The game now waits until a wearer has the effects attached. Suit damage and gas loss are unchanged.

## 0.1.99

- Choose Far Watch or Last Light for a remote island start. They are 3.7 km apart. Both get nine forage patches and rotating salvage beaches.
- Round Robin assigns first arrivals to Landing Shelf, High Bench, Outer Ridge, Far Watch and Last Light in turn. For a personal supply drop on each island, choose a Community start.
- Brutal Brutal and Brutal Brutal Community keep the Brutal equipment. Drinking water is the only ration. Find food after the wave.
- Back up older saves. The two new islands raise the seabed near X −1330 Z −1280 and X 1320 Z 1330. Update the host and clients together.

## 0.1.98

- The belt around Endurance now has 48 asteroids. The original 16 keep their positions, shapes and ore seams. From the ground, asteroids appear at 18% of their full diameter. They grow back to full size during ascent.
- Use a Deep Miner Cartridge on a broad upper face to see the asteroid's name and ore mix. Electric and combustion Deep Miners stop inside the rock and extract that mix. The station and empty space have no deposit.
- The star field, galactic band and eight-night moon stay visible from orbit even during local daylight.
- Back up existing saves and use the same terrain package on the host and all clients.

## 0.1.97

- Miller's Tide unlocks seven Tier One Rocket Manufactory kits. Search for **Crew** to find Crew Parts, electronics, the cable connector, chair and screen. Search for **Orbital** to find the launch mount and its payload. The kits use the game's original costs and print times.
- The crew cable connector can be placed with an occupied off hand and returns the connector kit when dismantled. Crewed flight remains experimental.

## 0.1.96

- Both wind turbines now use the wind speed shown on the compass. Output and rotation increase with wind speed. Crosswinds keep dry, open turbine bays running at reduced output.
- Each island has nine ground forage patches. All four receive matching crop and stack rolls each tide. Local obstructions can still block drops.
- Added a star field and an eight-night lunar cycle. Moonlight brightens the coast, clouds and ocean as the moon waxes. Starlight remains at new moon. Solar generation is unchanged.
- Brutal and Brutal Community now include a bag of six cereal bars in each new player's landing capsule. Halved the Tidal Backup Turbine's audio gain.

## 0.1.95

- The handheld atmos analyzer shows only water while submerged. Equipment scans still show the contents of the target.
- Ocean intakes and incoming waves follow the outdoor temperature. New seawater contains 10% Water and 90% Polluted Water by volume. Use a Water Purifier to treat it.
- The Tidal Backup Turbine passes both kinds of water to its outlet. The power socket lines up with the cable, and the tooltip checks connections while waiting for the host.
- Old shelf cobalt deposits now appear as gold. Fixed a rendering error when loading retired deposits. Deep and orbital cobalt remain available.

## 0.1.94

- Normal now has 60 steel frames, 150 steel sheets, six upright wind turbines, one Mk II oxygen tank and one 12 L water canister. Soybeans replace one switchgrass bag. Removed the solar panels, water tank, liquid nitrogen and trader crate.
- Standard Community and Brutal Community deliver personal supplies on first arrival. Brutal includes one door kit and an Arc Welder with a charged large battery.
- Runways, taxiways and waypoints survive waves. Exposed landing pads and visiting shuttles remain vulnerable.
- Completed the Endurance Rocket Dock in low orbit.
- Rebuilt the turbine with a steel inspection port, moving impeller, one-way inlet support and clearer fault messages.
- Cobalt moved from planetary veins to all four deep basins. Orbital deposits remain. Furnace ore offgas converts mole for mole to Pollutant.

## 0.1.93

- The wave destroys exposed trade pad sections and visiting trader shuttles. Seal the hangar before the crest arrives. A shuttle struck outside can be lost while its pad stays safe.

## 0.1.92

- Dawn and dusk now light the coast gradually. Sunset colors follow the disk across the sea and cloud edges. High cirrus keeps its glow after lower clouds fall into shadow.
- The normal 10–150 °C warming and cooling periods each last about a quarter of the local day.
- Fixed sunrise detection for the morning wind shift and Dawn Gale forecast on Miller's backward-running orbital clock.

## 0.1.91

- The Lightning Rod now supports all 24 grid orientations with smart placement and manual rotation. The cable socket and three occupied cells rotate with the mast. The Tidal Backup Turbine stays upright.

## 0.1.90

- Sealing a submerged room traps seawater on every flooded level. Closing the last opening stops the inflow even during a wave. Drain the room with a Passive Liquid Inlet or Liquid Vacuum. Reopening a door to the sea lets water back in.

## 0.1.89

- Refill follows the crest. Unfinished digs wait for the next wave.
- Nearby players keep clearance and a route out. Distant cable and pipe changes no longer interrupt refill.
- Multiplayer restores the original soil on refill and join. The dedicated console reports the build and refill results.

## 0.1.88

- Use a screwdriver to install the Lightning Rod's 10 cable coils and wire cutters to remove the wiring. Updated the Stationpedia instructions.

## 0.1.87

- The retreating wave now checks the actual shape of each dig. Players between holes and buildings near an open mine no longer block refill across the entire area.
- Protected tunnels keep their entrances and shafts. Player-added dirt stays in place and mined ore stays depleted. The host logs the number of soil samples restored and skipped each pass.

## 0.1.86

- The Tidal Backup Turbine reaches 900 W with two frames (4 m) of drop or more at 10 L/s with a clear return. One frame still produces about 153 W. Slower flow or backpressure reduces output.

## 0.1.85

- The Tidal Backup Turbine now passes up to 10 L/s. At full flow with no backpressure, a 4 m drop generates about 305 W and a 12 m drop reaches 900 W. Energy per litre stays the same.
- The amber return supports powered Liquid Volume Pumps, turbo pumps drawing from the return, and Active Liquid Outlets. The turbine also recognizes pipe-mounted Passive Liquid Drains and allows an analyzer on the inlet.
- A running turbine makes a local whir and water sound. Aim at its housing to see generated watts and flow or the cause of a stoppage. Nearby players receive readings from the host.

## 0.1.84

- The wave now fills open-top basins built from airtight frames or panels. They retain water up to the lowest opening. You can pump it out after the wake.
- Fixed a distance conversion that sent the search for small pools to the wrong coordinates away from the map center.
- Dirt refill resumes after unrelated cable or pipe work elsewhere on the map. Nearby players and construction still protect connected excavations. Mined ore stays depleted.

## 0.1.83

- Direct wave hits and active flooding burst exposed normal and smart gas and liquid canisters and Mk I and Mk II portable tanks. This includes mounted canisters and connected tanks. Pressurized containers explode and vent once. Empty containers pop without blast damage.
- Outdoor air drops to 10 °C for the four minutes of the Dawn Gale. The normal temperature cycle resumes afterward.
- During gales, nearby ground strikes can land every 4–8 seconds alongside the lightning in the clouds. Each bolt heading for a rod has a 50% chance to bypass it and hit a nearby exposed surface. Misses can start fires and give no power. All rods on the same grid share three charges per storm. Rain keeps its usual protection.
- The updated `WeatherDoorControl.ic10` example keeps the names `Tide Sensor`, `Tide Gate` and `Wave Horn`. It closes the gates for waves and dawn gales and sounds the horns during the crossing. Rain alone leaves the gates open.

## 0.1.82

- Each Weather Station now uses the same three standard readings in default and filtered operation. Clear readings are all zero. Active timers count negative seconds from the start of the event, including on joining clients.
- A station follows its selected event during overlaps and retains the selection across saves. Write zero to restore the default wave priority. The tooltip follows the selected event.
- **Before the next wave**, replace older Miller's Tide scripts that decode alert bits from `Setting`. It now returns only the configured hash or zero. The updated gate examples use standard weather fields. The optional `Output` signal runs map-wide horns.

## 0.1.81

- The wave destroys air conditioners, gas filtration units, electrolyzers, combustors, nitrolyzers and fermenters from Kit (Atmospherics). Both APC orientations and all sizes of base transformer are vulnerable too.
- Direct hits and water entering through an opening can destroy these devices. Checks use the machine's body so floodwater behind a sealed wall or floor leaves dry equipment safe.

## 0.1.80

- Increased the Dawn Gale from 15 m/s to 36 m/s with gusts up to 60 m/s. The compass shows live gale speeds. Turbines retain their native storm output limits.
- Gusts throw exposed jetpack users upward and downwind. Seated, sheltered and submerged players are exempt from the jetpack effect.
- Added branching cloud lightning, fading trails, brighter return strokes, faster dark clouds and louder thunder during the gale. These flashes leave rain's ground strikes and lightning rod limits unchanged.

## 0.1.79

- Default Weather Stations now report the same event on Mode, NextWeatherHash and NextWeatherEventTime. A local wave takes priority from its 30-second warning through the wake. The station then returns to any ongoing rain or gale.
- The timer follows the game's signed countdown, including for multiplayer clients joining an active storm. Existing filters keep their zero timer during active weather.
- Added a standard IC10 example and switched the turbine shelter example to the separate wave timer so gales can power the turbines.

## 0.1.78

- The retreating wave refills unoccupied excavations from the original terrain, including digs in existing saves. Player-added dirt stays in place and mined ore stays depleted.
- Connected tunnels stay open around construction, rooms, pipes, cables and nearby players. The host spreads the work across frames and rechecks terrain before each addition.

## 0.1.77

- Raised the chance of a washed-up potato stack from 5% to 7.5% on dry ground and from 10% to 15% on exposed roofs and platforms. Fern chances and stack sizes are unchanged.

## 0.1.76

- Fixed washed-up salvage crates disappearing when they carried duct tape. Each roll now gets its own slot.

## 0.1.75

- Fixed placement rotation for the Lightning Rod and Tidal Backup Turbine. Both stay upright and can face any of the four horizontal directions. An arrow on the preview points toward the floor cable socket.

## 0.1.74

- Set an outdoor Weather Station to follow the wave, rain, or dawn gale independently. The new WeatherFilters IC10 example shows all three. Unconfigured stations keep their existing readings.
- Each lightning strike supplies up to 5,000 W for one second. Rods on the same power grid share three captures per rainstorm. Adding rods increases coverage and keeps the same odds and limit.

## 0.1.73

- Removed the leftover generator housing from the Lightning Rod and Tidal Backup Turbine. The cable sockets remain at floor level.
- Fixed the bent beam and flickering steel on intact towers. Wreckage now appears only on destroyed units.

## 0.1.72

- Reduced lightning stun from 200% to 100% and the chance of a nearby strike hitting an exposed player on a clear high point from 30% to 15%.

## 0.1.71

- Fixed startup registration for the Tidal Backup Turbine and its Autolathe kit.
- Simplified the Lightning Rod to an open steel tower with a floor-level cable socket. The Tidal Backup Turbine also connects to floor-level cable.

## 0.1.70

- Added positional surf and a rising roar before the local crest. Shelter and water muffle both sounds.
- Queued delayed thunder so closely spaced lightning strikes keep their own sounds.
- Added the craftable Tidal Backup Turbine. Meter captured water from an elevated tank to a downhill outlet for emergency power.

## 0.1.69

- Reworked terrain materials for fine dry sand, a darker damp waterline, rippled submerged silt, and wet inland soil.
- Blended the nearshore color into the water depth, added finer breaker foam, and refined the giant crest and underwater lighting.
- Split the cloud deck into low cloud banks and high cirrus, refined rain streaks, and updated orbital ocean colors, twilight, and the accretion disk.
- Hid the visual seawater layer under confirmed solid ground. The cutout respects sealed rooms and reopens after a connected excavation reaches sea level.
- Bounded and reused dry-ground samples, skipped redundant cloud buffer uploads, and confined rain shelter caching to the nearby emitter. Native terrain and save data retain their existing format.

## 0.1.68

- Nearshore waves build steeper faces, curl landward, and collapse into foam. The wash runs up and drains down the beach as each breaker loses height.
- Breakers follow the ocean-connected shoreline. Open water keeps low swells, and isolated pools stay still.

## 0.1.67

- Added a steel Lightning Rod kit and a 6 m mast with separate placement, welding, wiring, and wreck visuals.
- The mast protects a 25 m radius when its tip is exposed. During rain, finished rods have a 30% chance to capture each eligible lightning check and share a five-strike limit that survives a save and reload.
- Captured strikes still make a flash, thunder, and camera shake. They offer 50 kW to the connected power network for one simulation second.

## 0.1.66

- Added High Bench and Outer Ridge as selectable landing sites for new worlds. The Normal starter autolathe follows the chosen landing site.
- The crest shades direct sunlight as it crosses Gargantua, throws up spray at nearby impacts, and leaves branching foam as the wake recedes.
- The host places salvage crates on rotating beaches shortly after the wake clears. The next wave can sweep away crates left exposed.
- An outdoor Weather Station reports a tide-only countdown, source bearing, and pressure estimate in psi. The Stationpedia guide covers tide-powered intake controls and how to collect water in a separate catch chamber.

## 0.1.65

- Added two layers of moving clouds with soft edges and shaded billows. The cloud banks follow the wind and darken during rain.
- Lightning brightens the clouds and surrounding sky. Nearby strikes briefly illuminate the ground and structures around the contact point.

## 0.1.64

- Wind turbines of every size, including mounted models, produce up to 50% more power in roofed bays with outdoor crossflow. Output tops out at the same turbine's unobstructed outdoor generation under the current weather.

## 0.1.63

- Increased thunder volume while keeping the four recordings, distance falloff, and shelter muffling.
- A nearby lightning strike gives exposed players a 5% chance to be hit. That rises to 30% on clear high points within the surrounding 18 m.
- A direct hit fills installed suit and carried-tool batteries and applies 200% stun. Health, suit condition, and held items are preserved.

## 0.1.62

- Wave floodwater destroys solar panels it reaches, including panels beneath an open hangar roof that shields them from the direct crest.
- Nearby lightning strikes are slightly more frequent during rain and leave a brief flame. Direct strikes can ignite exposed burnable items or combustible air through Stationeers' fire simulation.
- Added the Miller's Tide Weather Stationpedia guide and expanded the Workshop description with separate tide and rain detection instructions.

## 0.1.61

- Each nightly wave picks different dry-ground forage sites and varies where stacks land on exposed roofs and decks.
- Removed Brutal's starting cereal bars from the supply crate, landing capsule, and player uniforms.

## 0.1.60

- Reduced underwater visibility with blue-green haze that darkens and thickens at depth. The view ripples underwater and clears when the camera surfaces or enters a drained room.

## 0.1.59

- Fixed dry Area Power Controllers below sea level sparking or burning cables when a terminal snaps inside a sealed floor or wall frame. Water that reaches the terminal can still cause a short.

## 0.1.58

- Restored wave flooding and impacts in saves whose solar clock moved behind the saved wave pass. The physical sweep resumes from the current crest position.
- Added a route for floodwater to reach open exterior airlocks under cover when the approach connects to the passing wave.

## 0.1.57

- Extended the visible ocean into a curved, hazy horizon during high flight.
- Replaced the exposed surface islands at the start of orbit with an ocean globe featuring island chains, shallow banks, currents, and storm clouds.

## 0.1.56

- Raised the daytime outdoor temperature curve to 150 °C. The night plateau is 10 °C.
- Reduced the starting hydrochloric acid concentration to 0.5%. Existing saves halve planetary acid in the outdoor air and weather reservoirs on their first load with this update.

## 0.1.55

- The giant wave produces a heavy boom and a short, strong camera jolt when it hits an exposed structure near the player. The impact can also be felt from inside a sealed shelter.
- Distant lightning lasts from about 0.09 seconds to 1 second. Longer flashes have louder thunder at the same distance.

## 0.1.54

- Added windblown spray along the giant wave's crest, rolling mist ahead of it, and mist across the wake. Exterior mist is visible through windows.
- Wind turbines use airflow around their blades for power and rotation, including turbines attached to covered mounting surfaces.

## 0.1.53

- Water in isolated inland pits has a flat, still surface. Ocean-connected channels can carry swell, foam, and surf currents.

## 0.1.52

- Wide, clear turbine bays carry more wind through opposing openings. Narrow passages and crosswinds still reduce generation.
- Indoor turbine blade speed now tracks airflow while electrical output follows the wind power curve.

## 0.1.51

- Made the ocean and clouds visible from orbit on the night side and during eclipses. Reduced globe geometry and lighting updates.
- Deepened the open seabed by up to 0.9 m while preserving the shoreline and landing shelf. Compatible Miller's Tide saves retain their recorded terrain edits.
- Reused overlapping shoreline samples, reduced foam mesh uploads, and cached wave clipping bounds on clients.
- Reduced repeated voxel queries in server flood searches and lowered work for already flooded rooms.

## 0.1.50

- Swimmers ride the moving surface and visibly paddle. A gentle shoreward current can be swum against and fades away from the breakers.
- Jetpack nozzles release short trails of rising bubbles when firing underwater.

## 0.1.49

- Added a downwind compass to the top HUD using the same bearings as Stationeers' player compass. The prevailing wind turns at sunrise, and active weather can temporarily redirect it.
- Restored wave damage to composite walls and floors. Completed reinforced shell parts and the previously protected structures are immune to direct tidal damage.

## 0.1.48

- Reinforced windows and qualifying reinforced and composite walls, floors and frames resist wave damage.
- Indoor turbines generate when wind can enter and leave through separate dry openings. Wind direction, aperture, and path length affect output.

## 0.1.47

- Replaced the scattered whitecaps with low offshore swells and continuous coastal surf. Nearshore waves bend toward land, slow in the shallows and break into a wash of foam.
- Brightened the rendered daylight and outdoor shadows, with the boost fading in from dawn and out toward sunset.

## 0.1.46

- Exposed players are thrown forward and upward by the crest, with stronger hits imparting more momentum. It applies to all suit types, including HARM, and to players without a suit.
- A wave hit triggers a brief high exterior pressure warning for the suit. The warning uses the actual wave load at the point of impact.

## 0.1.45

- Added occasional lightning strikes that hit land and exposed structures, with a brief flash at the point of contact. Distant backdrop bolts are the most common type of lightning.
- Nearby strikes briefly shake the camera, with stronger shaking and louder, sharper thunder closer to the impact. Sealed shelter muffles the thunder.

## 0.1.44

- Reworked surface materials with sand on shores and flats and dark wet soil across the larger inland areas.
- Added small rolling waves near the player and flat whitecaps farther out to keep the distant ocean inexpensive to render.
- Reworked player movement in water with depth-based resistance and buoyancy.

## 0.1.43

- Removed the Gas Mask and its filters from Brutal starting supplies.
- Set starting and refreshed outdoor air to 10% oxygen and 2% steam. Additional nitrogen balances the mix.
- Rain increases coastal wind and exposed turbine output by 40%. Branching lightning is followed by one of four recorded thunder sounds, muffled inside sealed shelter.

## 0.1.42

- Replaced the standalone Brutal oxygen tank with a Smart Gas Canister in the human starting suit. It starts with pure oxygen at 18 MPa and 10 °C.

## 0.1.41

- Added a Gas Mask with two full pollutant filters already fitted to the Brutal hatch supplies box.

## 0.1.40

- Balanced ore drops from surface, underground, and asteroid veins against stock Normal yields per ore. Matched Deep Miner output to stock regional cycles while preserving the three custom ore mixes.
- Added one insulated Gas Tank Mk II to new Brutal worlds with pure oxygen at 18 MPa and 10 °C.

## 0.1.39

- Brutal starts with one upright wind turbine kit and a manual hatch kit with its iron sheet. The 30 steel frames come with 60 welding sheets.
- Manual hatches and manual floor hatches resist tidal wave damage. Open hatches can still let the wave in.
- Standard cables exposed to the wave burn out. Heavy cabling and covered standard cabling resist the wave.
- Reduced the number of roof and terrain checks needed to render outdoor rain.

## 0.1.38

- The tidal wave can enter rooms through exposed gaps in their walls and roofs, including missing or unfinished frame sections. Intact seals and terrain still block the water.
- Daytime coastal crosswinds build to 20% above the nighttime baseline and push harder against exposed jetpack flight.

## 0.1.37

- Wind turbines can find open exterior airlocks farther across a large bay. Turbines in the same connected dry area reuse the airflow check.

## 0.1.36

- Fixed rain appearing inside roofed shelters and sealed rooms. Outside rainfall stays visible through windows and open doors.

## 0.1.35

- Added a map-wide Weather Station signal for the wave and wake. The included IC10 script uses it to sound named Klaxons independently of the local door warnings.
- The exterior door controller closes for the local wave and the dawn gale. Rain alone leaves the doors open.

## 0.1.34

- Replaced Gargantua's 512 × 384 sky texture with a 3072 × 2304 version and sharpened the accretion disk and lensed rings.
- Added visible raindrops during active rain.
- Fixed ocean splash sounds when walking in a drained sealed underground room.

## 0.1.33

- Open exterior doors and hangar bays now let the nightly wave fill connected rooms with simulated water.
- Floodwater stays through the wake, then drains or evaporates through the normal liquid simulation.
- Submerged printers take repairable damage once per wave.

## 0.1.32

- Fixed the distant wave disappearing when viewed head-on.
- Added an uneven curling crest with white tips and foam streaks over the dark-blue wave face.
- Added a wind-only storm at dawn every six to eight days, with light sea mist and ash-storm-strength turbine output.

## 0.1.31

- Fixed the blue ocean layer showing through sealed rooms and drained shafts when viewed from above.
- Small, medium and large hangar doors now resist all wave damage. Close intact doors to block the crest.

## 0.1.30

- Reduced puddle search work and spread expensive wave catch-up across frames.
- Doubled nightly wash-up forage. About 90% is switchgrass hay, with rare potatoes and ground ferns.
- Solid terrain now shields structures underground when it blocks the incoming crest.
- Sealed underground rooms can drain through a Passive Liquid Inlet or Liquid Vacuum without pulling in seawater.

## 0.1.29

- Steel frames gain wave immunity at the airtight welding stage, including steel frame shapes from Advanced Airtight Frames before the plastic finish.

## 0.1.28

- Halved outdoor ozone to 0.75% in new worlds and existing saves. Nitrogen replaces the removed ozone to keep total gas density stable.

## 0.1.27

- Removed terrain material displacement that can open thin blue seams in the ground. Ground texture detail is retained.

## 0.1.26

- Reduced recurring work while walking the coast by optimizing ocean animation, turbine airflow checks and tide HUD updates.
- Added loose ferns in stacks of two to five to the nightly wash-up on dry ground.

## 0.1.25

- Spread nightly wash-up forage across dry ground, exposed roofs and open platforms, including bases far from the landing shelf.

## 0.1.24

- Added 6–10 m/s horizontal coastal winds that push exposed players and loose items and move surface ripples downwind.

## 0.1.23

- Fixed the Deep Miner Cartridge freeze by linking its location readout to the custom deposit map.
- Named all three deep mining zones and verified the landing shelf's surface and deep deposits contain no coal.

## 0.1.22

- Made standard airlocks, wide airlocks and blast doors immune to tidal wave damage. Close them to keep the wave out.

## 0.1.21

- Exposed iron frames lose 10% of their maximum health per crest.
- Swapped the Normal construction cargo to steel and gave Brutal 30 steel frames with matching welding sheets.
- Placed a prewelded Starter Autolathe on the Normal landing shelf so players can begin printing with their steel cargo.
- The wave takes half of a hard suit's maximum health and destroys exposed standard space suits. HARM Suits protect their wearers.

## 0.1.20

- Fixed surface sky lighting on multiplayer join and made the local ocean and crest renderer recover when the game camera is ready.
- Aligned Gargantua's accretion disk with the orbiting daylight direction that solar panels track.

## 0.1.19

- Made wind turbines generate through open exterior shutters and stop in a sealed bay.
- Added a local tide forecast to powered outdoor Weather Stations and an IC10 shelter example.
- Tripled average shoreline forage deposits, with switchgrass hay and potatoes in stacks of two to five.
- Added 1% Pollutant to the outdoor atmosphere.

## 0.1.18

- Gave built iron frames unlimited tidal pressure resistance on Miller's Tide.
- Added two powered airlock door kits and the steel and plastic needed to finish them to the Normal starter cargo.
- Each nightly crest clears exposed shoreline forage. Fresh switchgrass hay and occasional potatoes appear after the wake passes.

## 0.1.17

- Initial Steam Workshop release of Miller's Tide.
- Added an ocean survival world with alternating sunset tides, seawater fuel and a native rocket expedition chart.
- Added the furnished Endurance ring station and sixteen mineable low-orbit asteroids.
- Turned the three workshop printers toward the aisle, rerouted their cables and corrected the upper cladding. Existing Endurance saves receive the refit on load.
