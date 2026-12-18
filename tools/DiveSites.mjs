import { readFileSync, writeFileSync } from 'node:fs';
import { gunzipSync } from 'node:zlib';
import { terrainTileIndex, tileDepth, tileSize, worldSize } from './OrbitalAsteroids.mjs';

const world = new URL('../Mod/GameData/Worlds/MillerTide/', import.meta.url);
const layout = new URL('../runtime/TideDiveSites.Generated.cs', import.meta.url);
const seaLevel = 18;
const halfWidth = 5;
const meshOffset = 0.499;
const surfaceDensity = 127;
const islands = [
    ['Landing Shelf', ['Bell Rock', -183, 69], ['Broken Keel', 341, 411], ['Nereid', -181, -193]],
    ['High Bench', ['Kestrel', 497, -461], ['Cold Current', 883, -107], ['Pelagos', 217, -471]],
    ['Outer Ridge', ['Red Hook', -689, 141], ['The Narrows', -849, 567], ['Hadal', -637, 573]],
    ['Far Watch', ['Lookout', -1541, -1173], ['Lost Signal', -1063, -831], ['Meridian', -1589, -1395]],
    ['Last Light', ['Lantern', 1139, 1375], ['Afterglow', 1715, 1625], ['Limen', 1127, 1107]]
];

// Decode the shipped surface octree at 1 m spacing. As in ShorelineForage,
// each vertical column visits solid samples before the air above them.
function seabed(tile) {
    const bytes = gunzipSync(readFileSync(new URL(`Terrain/Terrain${tile}.dat`, world)));
    if (bytes.readInt32LE(0) !== tileDepth) throw new Error(`Unexpected depth in terrain tile ${tile}.`);
    let cursor = 4;
    const below = new Uint8Array(tileSize ** 2);
    const height = new Float32Array(tileSize ** 2).fill(NaN);
    function visit(x, y, z, size) {
        const kind = bytes[cursor++];
        if (kind === 0 && size > 1) {
            const step = size / 2;
            for (let child = 0; child < 8; child++) {
                visit(x + (child & 1) * step, y + ((child >> 1) & 1) * step, z + ((child >> 2) & 1) * step, step);
            }
            return;
        }
        if (kind !== 1) throw new Error(`Invalid voxel in terrain tile ${tile}.`);
        const density = bytes[cursor];
        cursor += 2;
        if (y > seaLevel || y + size <= 10) return;
        for (let row = z; row < z + size; row++) {
            const first = row * tileSize + x;
            if (density >= surfaceDensity) {
                below.fill(density, first, first + size);
            } else {
                for (let i = first; i < first + size; i++) {
                    if (below[i] < surfaceDensity) continue;
                    height[i] = y - 1 + meshOffset + (below[i] - surfaceDensity) / (below[i] - density);
                    below[i] = 0;
                }
            }
        }
    }
    visit(0, 0, 0, tileSize);
    if (cursor !== bytes.length - 4) throw new Error(`Unexpected length of terrain tile ${tile}.`);
    return i => below[i] >= surfaceDensity ? Infinity : height[i];
}

const xml = readFileSync(new URL('MillerTide.xml', world), 'utf8');
const samples = new Map();
const sites = [];
// Save IDs 0..9 belong to the original ruins. Append the new facilities as a group.
for (const facilities of [false, true])
for (const [island, near, far, facility] of islands) {
    const id = 'MillerTide' + island.replaceAll(' ', '');
    const start = xml.split(`<StartLocation Id="${id}">`)[1]?.split('</StartLocation>')[0];
    const position = start?.match(/<Position x="(-?\d+)" y="(-?\d+)"/);
    if (!position) throw new Error(`Missing island start for ${island}.`);
    for (const [index, [name, x, z]] of (facilities ? [facility] : [near, far]).entries()) {
        const distance = Math.hypot(x - Number(position[1]), z - Number(position[2]));
        const [min, max] = facilities ? [195, 310] : index === 0 ? [100, 250] : [300, 550];
        if (distance < min || distance > max || Math.abs(x % 2) !== 1 || Math.abs(z % 2) !== 1)
            throw new Error(`Invalid distance or grid alignment at ${name}.`);
        if (sites.some(s => s.name === name || Math.hypot(s.x - x, s.z - z) < 2 * halfWidth * Math.SQRT2))
            throw new Error(`Duplicate or overlapping dive site at ${name}.`);
        const site = { island, name, x, z, distance, heights: [] };
        sites.push(site);
        // Include the mesh samples bracketing all four edges of the 10 m square.
        const left = Math.floor(-halfWidth - meshOffset);
        const right = Math.ceil(halfWidth - meshOffset);
        for (let dz = left; dz <= right; dz++) {
            for (let dx = left; dx <= right; dx++) {
                const u = x + dx + worldSize / 2;
                const v = z + dz + worldSize / 2;
                const tile = terrainTileIndex(Math.floor(u / tileSize), Math.floor(v / tileSize));
                if (!samples.has(tile)) samples.set(tile, []);
                samples.get(tile).push([site, (v % tileSize) * tileSize + (u % tileSize)]);
            }
        }
    }
}
for (const [tile, points] of samples) {
    const height = seabed(tile);
    for (const [site, index] of points) site.heights.push(height(index));
}

const rows = sites.map(({ island, name, x, z, distance, heights }, index) => {
    const low = Math.min(...heights);
    const high = Math.max(...heights);
    const y = Math.ceil(high / 2) * 2 + 1;
    // The support layer straddles the seabed. Keep the whole fixture layer underwater.
    if (!Number.isFinite(low) || !Number.isFinite(high) || low <= y - 3 || high > y - 1.4 ||
        high - low > 0.15 || y + 1 >= seaLevel) throw new Error(`Unsafe footprint at ${name}: ${low} to ${high}.`);
    console.log(`${name} (${x}, ${y}, ${z}), ${distance.toFixed(0)} m from ${island}, ` +
        `ground ${low.toFixed(3)}–${high.toFixed(3)} m, depth ${(seaLevel - high).toFixed(3)}–${(seaLevel - low).toFixed(3)} m.`);
    const heading = index === islands.length * 2 ? '        // Research facilities in the same island order\n'
        : index < islands.length * 2 && index % 2 === 0 ? `        // ${island}\n` : '';
    return heading + `        ("${name}", ${x}, ${y}, ${z}),`;
});
const output = `// Generated by tools/DiveSites.mjs from Miller's Tide surface terrain tiles.
namespace MillersTide;

internal static class TideDiveSites
{
    // Near then far per island. Y is the first clear 2 m cell center above the supports.
    internal static readonly (string Name, int X, int Y, int Z)[] Sites =
    {
${rows.join('\n')}
    };
}
`;
if (process.argv.includes('--verify')) {
    if (readFileSync(layout, 'utf8').replace(/\r\n/g, '\n') !== output) throw new Error('Generated dive sites are out of date.');
} else {
    writeFileSync(layout, output);
}
