# Miller's Tide changelog

## 0.3.50 · Weather Station IC10

- Open the Storm Lookup Table or search Stationpedia by storm name, event ID or signed hash. Each event has an IC10 example.
- Open IC10 Door Controls to program two Small Hangar Door groups. WaveAndGaleDoors.ic10 also turns off idle motors once the doors open.

## 0.3.49 · Water seepage controls

- Water seepage starts on. Uncheck it on the difficulty screen or use F3 to run seepage off or seepage on. The world remembers your choice.
- Hosts can run clearroomwater in F3 to remove loose clean and polluted water from all rooms once. Stored water stays put. Waves and open breaches can refill rooms.

## 0.3.48 · Frozen puddles

- Winter air arrives dry. Existing moisture clears as outdoor air mixes.
- Aim a powered mining drill at a frozen polluted puddle and hold Primary Action. Release before digging the ground beneath it.
- At 30 loose water ice stacks, collect some before more can form. Coastal floes keep their usual mix.

## 0.3.47 · Launch mount foundations

- Terrain resting against the foot of a launch mount protects it from waves. Keep the rocket and towers sheltered separately.
- Waves respect enclosed rock chambers even if Stationeers gives them no room number. A passage around a corner can still open the chamber to the sea.

## 0.3.46 · Groundwater

- Exposed ground and unfinished or damaged frames seep faster at depth. Weld or repair, then drain the room.
- Dry tunnels no longer count as ocean breaches.

## 0.3.45 · Lunar ore

- Doubled iron, copper, silicon, coal, nickel, lead, silver and gold veins on the Moon. Look for all eight within 100 m of the landing area.
- Existing saves gain veins in intact rock. Mined veins stay depleted.

## 0.3.44 · Lunar gravity

- The lunar plateau now matches the stock Moon's 1.62 m/s² from arrival to touchdown. Jumps and jetpacks follow lunar gravity. Walking indoors keeps 1 g.

## 0.3.43 · Gas Fuel Generator flow

- A fully supplied Gas Fuel Generator is back to about 12.8 kW on a 20 °C hydrogen and oxygen mix. Full flow uses 7.1× the fuel and sends 7.1× the steam into the exhaust compared with 0.3.42.
- One 3.6 kW electrolyzer still supports 1.8 kW of generation. Allow enough exhaust capacity before opening a stored fuel supply.
- Methane and other hydrogen-free fuels use vanilla rates again.

## 0.3.42 · Generator output and room heat

- All starts now recover 50% of electrolysis power at 20 °C. A 3.6 kW electrolyzer supplies 1.8 kW of generation, including on Brutal Brutal.
- At full load the electrolyzer releases about 1.02 kW into room air. Its gases leave at 20 °C. The Gas Fuel Generator keeps its normal cooling and exhaust behavior.
- Electrolyzers warm thin air, too. Heated cells report small temperature changes more often in multiplayer.

## 0.3.41 · Gas Fuel Generators

- Gas Fuel Generators meter the fuel they burn. Electrolyzer production and power use stay the same.
- Generators stop reporting power when disconnected or unable to burn fuel.

## 0.3.40 · Moon landings

- The Moon launch mount builds itself around the rocket on touchdown in Survival and Creative. No welding or steel sheets required.
- Loading an existing save finishes incomplete lunar mounts under parked rockets and keeps their destination codes.

## 0.3.39 · Steel wave protection

- Stock steel frames and Advanced Airtight Frames steel supports, stairs, solid ramps, fillers and end caps survive waves at every stage. Open faces still let water in.
- Exposed thin steel pieces from Advanced Airtight Frames lose 20 health points per hit, even in a King Tide. Brace them against a full frame.

## 0.3.38 · Seasons and sea ice

- Seasons start enabled. Use the checkbox on the difficulty screen or set Seasons = false under [Server] in local.millerstide.cfg.
- Watch the autumn forecast. Winter brings snow, freezing pools and weaker sunlight. The open ocean stays liquid and waves continue.
- Mine coastal ice with a pickaxe or powered drill. Melt or crush it for 99% polluted water and 1% clean water.

## 0.3.37 · Electrolyzer output

- Electrolyzers turn 2 mol of clean water into 2 mol of hydrogen and 1 mol of oxygen. Filter the shared outlet and cool the room.
- Only Brutal Brutal and Brutal Brutal Community use realistic electrolysis, including existing saves. At 3.6 kW, each machine makes 0.54 mol of hydrogen and 0.27 mol of oxygen per minute.

## 0.3.36 · King Tides and structural leaks

- King Tides bring a 300 m crest, a 6 m drawdown and twice the wake. Check your HUD or weather station for the next tide. Existing Wave alerts cover the longer wake.
- Exposed iron frames lose 50% health per wave and 100% on a King Tide. A single wave breaks exposed, unsupported iron walls and iron wall-kit windows.
- Nearby damaged structures glow yellow. Follow the sound and spray of a leak and aim an Atmos Analyser at it to check integrity and flow.

## 0.3.35 · Island survival

- New worlds start with 2% oxygen and 0.2% steam. Existing saves retain their air unless the host opts in with -MillerTideLowOxygen. Back up before conversion.
- New seawater is 99% polluted. Passive open-ocean intake runs at 25% of the previous rate. Stored water, pumps and room drainage are unchanged.
- Dead calms stop wind for 2–5 minutes with 60 seconds of warning. Use HASH("MillerTideDeadCalm") to monitor them during rain. Solar still works in sunlight.
- Brutal Brutal island starts get 20 frames, 40 sheets, one manual hatch, one turbine and a 75% welder cell. Humans have 12 MPa oxygen, a personal bottle and an emergency bottle per crate. Print the Active Vent. Moon and Nightfall supplies stay the same.

## 0.3.34 · Daytime fog and island supplies

- Waves leave one potato per drop, with the same odds as before. Inventory stacking stays the same.
- Solar panels generate half their previous power.
- Fog only rolls in during daylight. Wind drops to 0 m/s and wind turbines stop. Surface solar panels supply 10% of their new output for three minutes. Watch for the 45-second warning.

## 0.3.33 · Rocket controls and airlocks

- Low Orbit mounts appear above Miller. Look for a Moon icon on lunar mounts and hover for landing guidance.
- Keep the selected rocket when data links reorder. Match avionics and engines to their own ship. Send route requests for server validation while the client display catches up.
- Floor inlets in closed standard and advanced airlocks isolate pipe gas during the cycle while still collecting liquid.
- Steel AAF frames, stairs and solid ramps resist waves and direct lightning. Exposed iron still takes wave damage.

## 0.3.32 · Orbital mounts and lunar alerts

- New orbital payloads at Miller deploy a finished mount. Hover over a chart stop for deployment instructions.
- Standard stations on the Moon report asteroid showers and solar storms. The defense laser shows green when ready.
- Opening impacts land across a wider area. Nearby cobalt glints until mined or expired.

## 0.3.31 · Weather stations

- Fixed Tidal Weather Station registration. Standard stations on default or Wave hold an existing local wave alert through clock retries.
