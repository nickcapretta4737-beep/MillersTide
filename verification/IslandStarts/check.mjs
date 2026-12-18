// Run with no arguments for all island pads or with x,z[,printerY] for each candidate.
// Example: node verification/IslandStarts/check.mjs -1330,-1280 1320,1330
import { readFileSync } from 'node:fs';
import { gunzipSync } from 'node:zlib';
import { terrainTileIndex, tileDepth, tileSize, worldSize } from '../../tools/OrbitalAsteroids.mjs';

const world = new URL('../../Mod/GameData/Worlds/MillerTide/', import.meta.url);
const sea = 18;
const tiles = new Map();

// Sample the shipped density field, independent of the generator's proposed elevations.
// Each X/Z column visits its lower octants first. Interpolate the last solid/air pair.
function surface(tile) {
    const data = gunzipSync(readFileSync(new URL('Terrain/Terrain' + tile + '.dat', world)));
    if (data.readInt32LE(0) !== tileDepth) throw new Error('Unexpected tile depth');
    const below = new Uint8Array(tileSize ** 2);
    const height = new Float32Array(tileSize ** 2).fill(-Infinity);
    let cursor = 4;
    function read(x, y, z, size) {
        const tag = data[cursor++];
        if (tag === 0 && size > 1) {
            const step = size / 2;
            for (let child = 0; child < 8; child++)
                read(x + (child & 1) * step, y + ((child >> 1) & 1) * step, z + (child >> 2) * step, step);
            return;
        }
        if (tag !== 1) throw new Error('Malformed terrain node');
        const density = data[cursor];
        cursor += 2;
        if (y > 256) return;
        for (let row = z; row < z + size; row++) {
            const start = row * tileSize + x;
            if (density >= 127) {
                below.fill(density, start, start + size);
            } else {
                for (let i = start; i < start + size; i++) {
                    if (below[i] < 127) continue;
                    height[i] = y - 1 + 0.499 + (below[i] - 127) / (below[i] - density);
                    below[i] = 0;
                }
            }
        }
    }
    read(0, 0, 0, tileSize);
    if (cursor !== data.length - 4) throw new Error('Unexpected terrain stream length');
    return height;
}

function elevation(x, z) {
    x += worldSize / 2;
    z += worldSize / 2;
    const tile = terrainTileIndex(Math.floor(x / tileSize), Math.floor(z / tileSize));
    if (!tiles.has(tile)) tiles.set(tile, surface(tile));
    return tiles.get(tile)[(z % tileSize) * tileSize + x % tileSize];
}

function measure(x, z, radius) {
    let low = Infinity, high = -Infinity;
    for (let i = -radius; i <= radius; i++) {
        for (let j = -radius; j <= radius; j++) {
            if (i * i + j * j > radius * radius) continue;
            const y = elevation(x + i, z + j);
            low = Math.min(low, y);
            high = Math.max(high, y);
        }
    }
    return { low, high, range: low.toFixed(2) + '–' + high.toFixed(2) + ' m' };
}

const args = process.argv.slice(2);
// A Round Robin option contains references to pads, with no coordinates of its own.
const xml = readFileSync(new URL('MillerTide.xml', world), 'utf8')
    .replace(/<!--[^]*?-->/g, '')
    .replace(/<RandomStartLocation\b[^>]*>[\s\S]*?<\/RandomStartLocation>/g, '');
const pads = args.length ? args.map(arg => {
    const [x, z, printer] = arg.split(',').map(Number);
    return { name: arg, x, z, radius: 16, printer };
}) : Array.from(xml.matchAll(/<StartLocation\s+Id="([^"]+)"\s*>([\s\S]*?)<\/StartLocation>/g), ([, name, body]) => {
    const [, x, z] = body.match(/<Position\s+x="(-?\d+)"\s+y="(-?\d+)"/);
    const [, radius] = body.match(/<SpawnRadius\s+Value="(\d+)"/);
    return { name, x: +x, z: +z, radius: +radius };
}).filter(pad => !['MillerTideNightfall', 'MillerTideMoon'].includes(pad.name)); // AsteroidLandingChecks covers orbital pads.
if (!pads.length) throw new Error('No starting sites found');
for (const { name, x, z, radius, printer } of pads) {
    if (!Number.isInteger(x) || !Number.isInteger(z) || radius < 1 || Math.max(Math.abs(x), Math.abs(z)) + 32 >= 1840)
        throw new Error('Invalid landing site or too close to the map warning band at ' + name);
    const pad = measure(x, z, radius + 7); // Include room for the lander beyond the spawn circle.
    const lathe = measure(x + 24, z - 10, 3);
    console.log(name, 'pad', pad.range, 'Autolathe', lathe.range, 'center', elevation(x + 24, z - 10).toFixed(3));
    if (!(pad.low > sea + 0.5 && pad.high - pad.low < 2 && lathe.low > sea + 0.5 && lathe.high - lathe.low < 0.25) ||
        (printer !== undefined && !(Math.max(printer - lathe.low, lathe.high - printer) < 0.15))) {
        console.error('Check ground clearance, slope and printer height at ' + name);
        process.exitCode = 1;
    }
}
