# Miller's Tide changelog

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
