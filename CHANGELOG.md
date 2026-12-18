# Miller's Tide changelog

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
