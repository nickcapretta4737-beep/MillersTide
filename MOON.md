# Miller’s Moon

**Before upgrading**, back up your world and disable the private Lunar Test edition. Enable one copy of Miller’s Tide. Use the same game and mod version on each client and the server.

The Moon shares the same save as the islands. Supported older island saves gain eight new terrain tiles in previously empty space. Worlds from Lunar Test retain their original lunar elevation. If the game asks to reset terrain, cancel the prompt and check the game build and mod files. Resetting terrain can discard your mining and construction changes. To go back to an older release, restore your backup.

If your Moon went missing in Lunar Test 0.2.2, use a backup made before the terrain reset. A recorded lunar landing mount can sometimes restore the original base terrain. It cannot restore lost edits.
## Arriving by EVA or shuttle

The Moon crosses the sky over eight planetary days. During ascent the sky image lines up with a round Moon in open space. **Fly toward X 1152, Y 2592, Z −1152** in EVA or in a piloted shuttle. The HUD counts down to the transfer boundary, 100 m above the visible globe. Approach from any direction. For the Mk3, unpark the shuttle, seat the crew and secure loose cargo in slots.

The view briefly fades as you transfer to a clear spot 76 m above the central landing area. You arrive at rest with the same heading. Look down and descend to land. The 2,000 × 2,000 m lunar terrain, buildings and tunnels remain on the same world grid. Other players can keep playing on Miller. Crewed rockets use the launch mounts described below.

| World | Plateau (X, Y, Z) | Arrival Y | Climb above Y to return |
| --- | --- | --- | --- |
| New world or first visit from a supported stable save | −768, 3384, −768 | 3460 | 3492 |
| Original lunar layout, including saves carried forward from 0.2.0 or 0.2.1 | −768, 2360, −768 | 2436 | 2468 |

Flying beyond the rim also returns you to open space on the Endurance side of the globe. If any base tile is missing, the orbital display warns that the Moon is unavailable. Exit without saving and check that all players have the same complete version.

On the lunar surface, look **south-southwest (about 203°), 32° above the horizon**. Miller stays in that part of the sky as you move. Its cloud bands and oceans change brightness with the sunlight. Gargantua follows the same light direction and its disk turns with the orbital plane.

The EVA ceiling is at least 3,800 m. The host selects the terrain layout for everyone on the server. The older layout keeps existing buildings and mined tunnels together.

The plateau uses the stock Moon's outdoor gravity of 1.62 m/s² (about 0.165 g). It takes effect as soon as you arrive 76 m above the landing area. Walking in a room gives you 1 g, just as on the stock Moon. The plateau has a vacuum, a flat landing area, craters, an eastern lava tube and ice near the poles. Use the deep-mining scanner to find solid ground. Cavities and thin rock can prevent placement.

### Find lunar ore

The Moon has 2,524 permanent veins. Look 80–100 m from the main landing area for iron, copper, silicon, coal, nickel, lead, silver and gold. Existing saves gain new veins in intact rock as the area loads. Mined veins stay depleted.

Mine the Moon's 176 dark seams for **coal**. Deep regolith contains 20% hydrocarbon, which a centrifuge separates into coal. Permanent lunar deposits do not contain cobalt. In a 0.2.0 save, the old lunar cobalt seams convert to coal and previously mined nodes stay depleted. This change leaves Miller and the orbiting asteroids alone.

After a shower, look for **blue glints** on open rock within 240 m. Each marks a cobalt cluster with at least one node left to mine. Use your regular mining tool. Each cluster has up to five nodes that follow the surface. The outside nodes wear away one at a time every 0.4 planetary days. The center disappears after two days, about 40 minutes of active play on a 20-minute day. Collected ore stays in your inventory. Intercepted asteroids and hits on top of buildings leave no deposit.

Choose Miller’s Moon for a fixed start. In Round Robin, choose the Moon on the host’s Start Conditions screen or before joining. This is a personal choice that preserves the five-island rotation. Each lunar arrival gets personal supplies. Standard starts use solar panels. Both Brutal tiers get the food and water capsule, three potato seed bags and a basic solar panel.

## Defend the base

- Print a Lunar Defense Laser kit at the Electronics Printer with 6 g steel, 2 g copper, 1 g gold and 1 g silicon. The kit can travel. **The turret can only be built on the Moon.**
- Weld the frame with 4 steel sheets and finish with wire cutters and 4 cable coils. Snap a floor cable into the power socket between the orange clips. Operate the orange switch above it. Budget 500 W per active unit and keep batteries charged.
- Each working, powered laser covers a 25 m horizontal radius and 25 m above and below its base. It fires only when an asteroid threatens an exposed player structure inside that coverage. An impact centered outside the radius can still hit a protected building at the edge. Empty rock, buried structures, loose items and players alone never trigger a shot.
- A 30-second warning precedes a shower every 6–10 planetary days. Each shower sends 32 rocks. Each has a separate 3 × 3 footprint of 2 m grid cells. Only the exposed top frame in a column can take damage. An iron frame can lose up to 20% of maximum durability and steel up to 5%. Terrain and roof layers shield the frames below.
- Solar storms recur every 3–5 days. A 30-second warning precedes a 90-second event with up to 80% less lunar solar power. Check for light curtains in the sky. On Miller, an eclipse can cut solar power by up to 90%.

The lightning bolt below the laser switch lights green when the laser is ready. If it stays dark, check construction, damage, the switch and available power.

## Lunar alarms

Use a powered standard Weather Station outdoors on the Moon. Read `NextWeatherHash` to identify the event. These values are for comparison in IC10. Leave `Setting` at its default.

| Event | IC10 comparison | Signed hash |
| --- | --- | ---: |
| Asteroid shower | `HASH("MillerTideAsteroidShower")` | 1651614148 |
| Solar storm | `HASH("MillerTideSolarStorm")` | -1085189298 |

`Mode` is 1 during the 30-second warning, 2 during the event and 0 when clear. `NextWeatherEventTime` counts down in seconds and goes negative during the event. A shower takes priority during an overlap. Check power before treating zeroes as clear. For a warning about waves on Miller, read a station built on the islands.

## First landings

**Build your own Launch Mount on Miller.** The islands have no automatic landing site. Before flying a rocket from the Moon, confirm there is an available surface mount on the rocket map. If nobody has built one yet, reach Miller by EVA or shuttle to set one up.

Look above Miller on the rocket map for the Moon icon marked **Moon • First landing**. Hover over it to see the destination code. The server places an unfinished orbital mount if there is a clear lunar site and a free launch node. A rocket can land there before the mount is complete. The mount finishes around the rocket on touchdown in both Survival and Creative. You can depart without welding or supplying steel sheets. If a rocket is already parked on an unfinished lunar mount, loading the save completes that same mount and preserves its destination code. A dismantled starter does not respawn.

Older saves keep any existing **Miller • First landing** mount. To finish one, use a screwdriver and 4 steel sheets on the upright, then weld with 4 more sheets.

## Opening a crew route

Send an uncrewed rocket to the main chart location with an **Orbital Launch Mount Payload** inside a powered Payload Bay Large. Once stopped, open the bay and use **Deploy**. Hover over a main location to see the deployment hint. All nine primary destinations accept a mount payload, including Mann's Planet Orbit, Edmunds' Planet Orbit, Endurance Rendezvous and Cooper Station Approach. Survey deposits such as Mann's Frozen Condensate have separate mining actions.

In Survival, select the new **mount under Low Orbit** for the crewed trip. Away from the Moon, weld any unfinished orbital delivery fitting with one steel sheet. The first lunar starter is the only unfinished mount that accepts a crew.

## Travel, power and data

For crewed and automated rockets, choose the destination mount on the rocket map. Fly from Miller to an available lunar orbital mount, then choose an available surface mount for the return flight. Keep enough fuel for both legs. Crewed rockets follow their flight plan through the EVA boundary.

- **Data and power** — Wire a Ground Microwave Pylon into the base on Miller and an Orbital Microwave Pylon into the base on the Moon. Leave clear sky above both. With both off, use the screw on either pylon to select the other, then pull the lever once. The two cable networks now share power and logic channels 0–7 in both directions. Switching off either end or blocking its sky breaks the link.
- **Rocket control** — Wire the rocket’s Data Downlink to its avionics. At each base, connect a powered Rocket Data Uplink to a Rocket Motherboard and select that downlink. Both bases can pair to the same rocket.
- **Beacon guidance** — In EVA, select a powered stationary beacon with the tracking cartridge. From Miller, follow the Moon approach reading. From the Moon, follow the climb instruction. Once you cross over, the tracker shows the actual beacon.
- **Supply drops** — Put `[Moon]` anywhere in the name of a Rocket Payload Bay or Large Payload Bay to send a delivery payload to the Moon. Set X and Z to a flat, open site, for example **X −740, Z −740** on a fresh map. The rocket still deploys from Miller’s Tide Orbit. A stationary bay still needs zero gravity and clearance below it. The box releases 8 m above lunar ground. If the site is blocked, the box stays in its bay. Remove the tag to send supplies to Miller. This label affects delivery payloads only.
