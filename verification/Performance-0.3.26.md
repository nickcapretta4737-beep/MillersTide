# Miller’s Tide 0.3.26 performance notes

## Where time went on the previous build

In five regular Miller’s Tide 0.3.25 client samples, wind surveys averaged between 10.87 and 16.95 ms per frame. The sample after wave 51 averaged 30 FPS, 33.12 ms per frame and 16.95 ms in wind. Rocket services measured 0.00 ms at the precision of that sample. GPU timing was unavailable. The trace describes the previous build and does not establish a new frame rate.

## Offline comparisons

| Workload | 0.3.25 | 0.3.26 |
| --- | ---: | ---: |
| Neighbor queries per survey, 36 turbines in one sealed space | 15,552 | 432 |
| Median survey time in the sealed space | 2.92 ms | 0.21 ms |
| Median survey time with an outlet flooded | 2.78 ms | 0.31 ms |
| Median survey time with openings on opposite sides | 2.38 ms | 2.24 ms |
| Terrain reads for 96 turbines spread across eight farms | 4,800 | 2,112 |
| Sky checks for those farms | 768 | 320 |
| Median retained-water mixing time for 2,048 cells | 0.47–0.48 ms | 0.35 ms |

The airflow comparison matched 13,644 readings across the two implementations. Host results depend on the layout. Large buildings with opposite doors still need airflow paths traced through them. These measurements use test worlds and cannot be added together to predict live FPS.

## Multiplayer

The server sends a complete set of rotor conditions after surveying the bank. It groups changes up to eight times per second and repeats stable readings every two seconds. The 96-rotor test used three packets totaling 2,448 bytes per update before transport overhead. Clients still calculate gusts, power and animation from the readings.

In a simulated connection, 120 synchronized client frames required zero local wind surveys. The test also exercised an incomplete set, duplicate and reordered messages, a non-host sender, a timeout and a fresh connection. After 4.5 seconds without a complete update the client starts checking locally again. Above 4,096 rotors the game uses local surveys.

## Live check

With matching versions on the server and clients, stand in the same spot facing the wind farm. Use `tideperf` for a ten-second sample. Repeat after the wave with the same graphics preset and view. On a connected client, look for `Server wind` covering the sample, `local rotor surveys 0`, the wind time and p95 frame time. Hosts and single-player games should still show local surveys. A 90 FPS frame takes about 11.1 ms.
