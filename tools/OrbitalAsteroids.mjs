import { createHash } from 'node:crypto';
import { readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { gunzipSync, gzipSync } from 'node:zlib';
import { iceFor } from './OrbitalIce.mjs';

export const tileDepth = 10;
export const tileSize = 1 << tileDepth;
export const worldSize = 4 * tileSize;

const distortionLimit = 0.22;
const densityRate = 0.35;
const transitionDistance = 0.5 / densityRate;
const solidDensity = 128;
const exposedDensity = 164;
const patchSurfaceCount = 14;
const patchRadiusSquared = 49;
const legacyBranchRadius = 3;
const adjacent = [[1, 0, 0], [-1, 0, 0], [0, 1, 0], [0, -1, 0], [0, 0, 1], [0, 0, -1]];

// Published one-body tiles. Preserve the first rock, including its native ore roots, in each tile.
const previousChecksums = {
    2: -777629177, 3: 943613205, 6: 251699493, 7: -942203327,
    10: -1053179113, 11: 678454849, 14: -952427476, 15: 1939445644,
    34: -899130658, 35: -41779629, 38: -1610452988, 39: 750356429,
    42: -1154231231, 43: -1538452808, 46: 1727548811, 47: 719225395
};

const asteroids = [
    { name: 'Foundry', center: [330, 1995, -115], radii: [36, 27, 30], top: 0.68, seed: 3, material: 5,
        ores: { Iron: 10, Nickel: 4, Cobalt: 2 } },
    { name: 'Copperback', center: [-295, 2020, -145], radii: [31, 24, 25], top: 0.66, seed: 7, material: 6,
        ores: { Copper: 10, Gold: 3, Silver: 3 } },
    { name: 'Silica Ridge', center: [120, 1984, 355], radii: [32, 24, 35], top: 0.72, seed: 11, material: 7,
        ores: { Silicon: 10, Iron: 4, Copper: 2 } },
    { name: 'Deepmetal', center: [-390, 1990, 315], radii: [48, 36, 39], top: Infinity, seed: 17, material: 5,
        ores: { Nickel: 6, Cobalt: 5, Gold: 2, Uranium: 2, Lead: 3 } },
    { name: 'Outer Anvil', center: [-1350, 1945, -1320], radii: [35, 27, 31], top: 0.72, seed: 19, material: 5,
        ores: { Iron: 11, Nickel: 4, Cobalt: 2 } },
    { name: 'Silver Spur', center: [-610, 1960, -1170], radii: [32, 25, 27], top: Infinity, seed: 23, material: 6,
        ores: { Copper: 7, Silver: 6, Gold: 3 } },
    { name: 'Flint Shelf', center: [520, 1950, -1225], radii: [30, 26, 36], top: 0.67, seed: 29, material: 7,
        ores: { Silicon: 10, Iron: 4, Copper: 2 } },
    { name: 'Cobalt Crag', center: [1330, 1940, -1440], radii: [44, 31, 35], top: Infinity, seed: 31, material: 5,
        ores: { Cobalt: 8, Nickel: 6, Lead: 3 } },
    { name: 'Iron Step', center: [-1165, 1978, -535], radii: [31, 28, 30], top: 0.64, seed: 37, material: 5,
        ores: { Iron: 10, Silicon: 4, Nickel: 2 } },
    { name: 'Long Copper', center: [1195, 1900, -350], radii: [42, 24, 29], top: 0.73, seed: 41, material: 6,
        ores: { Copper: 11, Lead: 3, Gold: 2 } },
    { name: 'Basalt Fork', center: [-1180, 1990, 420], radii: [37, 29, 34], top: Infinity, seed: 43, material: 5,
        ores: { Iron: 7, Nickel: 5, Cobalt: 4 } },
    { name: 'Glass Knuckle', center: [1190, 1975, 470], radii: [29, 25, 33], top: 0.70, seed: 47, material: 7,
        ores: { Silicon: 10, Copper: 4, Silver: 2 } },
    { name: 'Pitch Bastion', center: [-1480, 1905, 1330], radii: [39, 30, 32], top: Infinity, seed: 53, material: 5,
        ores: { Nickel: 7, Cobalt: 4, Lead: 4, Uranium: 2 } },
    { name: 'Gilded Chip', center: [-525, 1925, 1195], radii: [30, 26, 31], top: 0.70, seed: 59, material: 6,
        ores: { Copper: 7, Gold: 6, Silver: 3 } },
    { name: 'Far Foundry', center: [475, 1920, 1160], radii: [43, 29, 34], top: 0.68, seed: 61, material: 5,
        ores: { Iron: 10, Silicon: 5, Nickel: 3 } },
    { name: 'Lead Lantern', center: [1380, 1955, 1335], radii: [35, 30, 34], top: Infinity, seed: 67, material: 7,
        ores: { Lead: 8, Silver: 4, Cobalt: 3, Uranium: 2 } },

    // Two more independent rocks in each existing orbital tile.
    { name: 'Iron Wake', center: [-1156, 1955, -1696], radii: [33, 25, 35], top: 0.65, seed: 1202, material: 5,
        ores: { Iron: 10, Nickel: 5, Lead: 2 } },
    { name: 'Beacon', center: [-1692, 1980, -1152], radii: [40, 28, 31], top: 0.70, seed: 77, material: 6,
        ores: { Copper: 8, Gold: 4, Silicon: 3, Silver: 2 } },
    { name: 'Pale Glass', center: [-368, 1930, -1676], radii: [31, 31, 42], top: 0.72, seed: 83, material: 7,
        ores: { Silicon: 10, Silver: 4, Lead: 2 } },
    { name: 'Blue Hook', center: [-112, 1870, -1384], radii: [38, 34, 38], top: 0.64, seed: 89, material: 5,
        ores: { Cobalt: 9, Nickel: 4, Iron: 3, Copper: 2 } },
    { name: 'Westward', center: [-1700, 1885, -110], radii: [29, 26, 34], top: 0.68, seed: 95, material: 5,
        ores: { Iron: 7, Lead: 4, Nickel: 4, Uranium: 2 } },
    { name: 'Sundial', center: [-1696, 1895, -632], radii: [36, 29, 30], top: 0.69, seed: 1452, material: 5,
        ores: { Nickel: 8, Silicon: 5, Gold: 3 } },
    { name: 'Red Shoal', center: [-140, 1965, -904], radii: [43, 32, 41], top: 0.73, seed: 107, material: 6,
        ores: { Copper: 9, Iron: 5, Cobalt: 2 } },
    { name: 'Driftwood', center: [-616, 1945, -640], radii: [34, 24, 37], top: 0.65, seed: 113, material: 7,
        ores: { Silicon: 8, Iron: 5, Lead: 3 } },
    { name: 'Sickle', center: [864, 1960, -1688], radii: [41, 27, 33], top: 0.70, seed: 119, material: 5,
        ores: { Nickel: 8, Gold: 4, Silver: 3, Uranium: 1 } },
    { name: 'Sunspot', center: [350, 1915, -1700], radii: [32, 30, 29], top: 0.72, seed: 125, material: 6,
        ores: { Gold: 6, Copper: 6, Silicon: 4 } },
    { name: 'South Point', center: [1692, 1915, -1140], radii: [39, 33, 40], top: 0.64, seed: 131, material: 5,
        ores: { Iron: 10, Lead: 4, Cobalt: 3 } },
    { name: 'Rust Belt', center: [1124, 1865, -1684], radii: [30, 25, 36], top: 0.68, seed: 137, material: 7,
        ores: { Silicon: 9, Copper: 5, Nickel: 3 } },
    { name: 'Chisel', center: [656, 1950, -648], radii: [37, 28, 32], top: 0.69, seed: 143, material: 5,
        ores: { Iron: 8, Cobalt: 3, Nickel: 3, Copper: 2 } },
    { name: 'Quartz Cap', center: [864, 1865, -104], radii: [44, 31, 28], top: 0.73, seed: 149, material: 7,
        ores: { Silicon: 11, Gold: 3, Copper: 3 } },
    { name: 'Kestrel', center: [1180, 1950, -916], radii: [35, 34, 39], top: 0.65, seed: 155, material: 5,
        ores: { Nickel: 7, Silver: 4, Iron: 4, Uranium: 2 } },
    { name: 'Strand', center: [1700, 1905, -420], radii: [42, 26, 35], top: 0.70, seed: 161, material: 7,
        ores: { Lead: 6, Copper: 5, Gold: 3, Silicon: 2 } },
    { name: 'Copper Gate', center: [-1680, 1965, 608], radii: [33, 29, 31], top: 0.72, seed: 167, material: 6,
        ores: { Copper: 11, Silver: 4, Nickel: 2 } },
    { name: 'Frostline', center: [-1132, 1955, 924], radii: [40, 32, 42], top: 0.64, seed: 173, material: 7,
        ores: { Silicon: 8, Lead: 3, Iron: 4, Gold: 2 } },
    { name: 'Parallax', center: [-104, 1880, 884], radii: [31, 24, 38], top: 0.68, seed: 179, material: 6,
        ores: { Silver: 6, Copper: 6, Cobalt: 3, Nickel: 2 } },
    { name: 'Magnet', center: [-672, 1965, 660], radii: [38, 27, 34], top: 0.69, seed: 185, material: 5,
        ores: { Iron: 9, Nickel: 6, Gold: 2 } },
    { name: 'Nightfall', center: [-1168, 1900, 1692], radii: [29, 30, 30], top: 0.73, seed: 191, material: 7,
        ores: { Lead: 7, Copper: 4, Cobalt: 3, Uranium: 2 } },
    { name: 'Broken Tooth', center: [-1172, 1980, 1376], radii: [36, 33, 41], top: 0.65, seed: 197, material: 5,
        ores: { Cobalt: 8, Nickel: 4, Iron: 3, Gold: 2 } },
    { name: 'Skylark', center: [-600, 1965, 1700], radii: [43, 25, 37], top: 0.70, seed: 203, material: 7,
        ores: { Silicon: 8, Copper: 5, Iron: 4 } },
    { name: 'Meridian', center: [-104, 1865, 1424], radii: [34, 28, 33], top: 0.72, seed: 209, material: 5,
        ores: { Nickel: 8, Iron: 4, Silver: 3, Lead: 2 } },
    { name: 'Ballast', center: [668, 1935, 624], radii: [41, 31, 29], top: 0.64, seed: 215, material: 5,
        ores: { Iron: 8, Lead: 5, Silicon: 3, Copper: 2 } },
    { name: 'Faraday', center: [924, 1985, 916], radii: [32, 34, 40], top: 0.68, seed: 221, material: 6,
        ores: { Copper: 9, Gold: 3, Cobalt: 3, Silver: 2 } },
    { name: 'Tarnish', center: [1668, 1945, 152], radii: [39, 26, 36], top: 0.69, seed: 227, material: 6,
        ores: { Silver: 6, Nickel: 6, Lead: 3, Uranium: 1 } },
    { name: 'Hammerhead', center: [1700, 1940, 640], radii: [30, 29, 32], top: 0.73, seed: 233, material: 5,
        ores: { Iron: 10, Nickel: 4, Silver: 3 } },
    { name: 'Shale', center: [160, 1965, 1700], radii: [37, 32, 28], top: 0.65, seed: 2602, material: 7,
        ores: { Silicon: 9, Copper: 5, Cobalt: 2 } },
    { name: 'Dovetail', center: [628, 1950, 1656], radii: [44, 24, 39], top: 0.70, seed: 245, material: 7,
        ores: { Lead: 7, Iron: 4, Silver: 4, Nickel: 2 } },
    { name: 'Pioneer', center: [1144, 1890, 1692], radii: [35, 27, 35], top: 0.72, seed: 251, material: 5,
        ores: { Nickel: 8, Cobalt: 5, Silicon: 3, Iron: 2 } },
    { name: 'North Star', center: [1688, 1915, 1128], radii: [42, 30, 31], top: 0.64, seed: 2752, material: 6,
        ores: { Copper: 8, Gold: 4, Silver: 3, Uranium: 2 } }
];

export function terrainTileIndex(x, z, y = 0) {
    const coarse = (x >> 1) | ((y >> 1) << 1) | ((z >> 1) << 2);
    const fine = (x & 1) | ((y & 1) << 1) | ((z & 1) << 2);
    return 8 * coarse + fine;
}

export function buildField() {
    const fields = asteroids.map(asteroid => {
        const { center, radii, top } = asteroid;
        const shortest = Math.min(...radii);
        const shelf = center[1] + top * radii[1];
        const normalizedExtent = 1 + distortionLimit + transitionDistance / shortest;
        const min = center.map((c, i) => Math.floor(c - normalizedExtent * radii[i] - 2));
        const max = center.map((c, i) => Math.ceil(Math.min(c + normalizedExtent * radii[i],
            i === 1 ? shelf + transitionDistance : Infinity) + 2));
        const offset = [worldSize / 2, 0, worldSize / 2];
        const tiles = center.map((c, i) => Math.floor((c + offset[i]) / tileSize));
        const origin = tiles.map((t, i) => t * tileSize - offset[i]);
        if (min.some((value, i) => value < origin[i]) || max.some((value, i) => value >= origin[i] + tileSize)) {
            throw new Error(`${asteroid.name} extends into a neighboring terrain tile.`);
        }
        const tile = terrainTileIndex(tiles[0], tiles[2], tiles[1]);
        if (tiles[1] !== 1 || !(tile in previousChecksums)) throw new Error(`Invalid orbital terrain tile ${tile}.`);
        const profile = 'MillerTideOrbit' + asteroid.name.replaceAll(' ', '');
        return { ...asteroid, shortest, shelf, min, max, origin, tile, profile };
    }).sort((a, b) => a.tile - b.tile);

    // Coarse terrain renderers must never contain two rocks, even allowing for the
    // extra voxels sampled at chunk boundaries. This keeps their distant pivots independent.
    if (new Set(fields.map(rock => rock.profile)).size !== 48 || fields.length !== 48)
        throw new Error('Expected 48 distinct orbital survey sites.');
    const chunks = new Map();
    for (const rock of fields) {
        // Keep drilling and approach space inside the playable area. The map's
        // warning band begins at 1840 m and the orbital LOD band spans 1792–2048 m.
        if ([0, 2].some(i => rock.min[i] <= -1820 || rock.max[i] >= 1820) || rock.min[1] < 1792 || rock.max[1] >= 2048)
            throw new Error(`${rock.name} is too close to the edge of the usable field.`);
        const [x0, , z0] = rock.min.map(v => Math.floor((v - 32) / 256));
        const [x1, , z1] = rock.max.map(v => Math.floor((v + 32) / 256));
        for (let x = x0; x <= x1; x++) {
            for (let z = z0; z <= z1; z++) {
                const key = x + ',' + z;
                if (chunks.has(key)) throw new Error(`${rock.name} shares LOD chunk ${key} with ${chunks.get(key)}.`);
                chunks.set(key, rock.name);
            }
        }
    }
    fields.forEach((rock, index) => { rock.iceIndex = index; });
    return fields;
}

function fieldTiles(fields) {
    const tiles = new Map();
    for (const rock of fields) {
        if (!tiles.has(rock.tile)) tiles.set(rock.tile, []);
        tiles.get(rock.tile).push(rock);
    }
    if (tiles.size !== 16 || [...tiles.values()].some(group => group.length !== 3))
        throw new Error('Every orbital tile needs three rocks.');
    return tiles;
}

function density(rock, x, y, z) {
    const dx = x + 0.5 - rock.center[0];
    const dy = y + 0.5 - rock.center[1];
    const dz = z + 0.5 - rock.center[2];
    const shape = Math.hypot(dx / rock.radii[0], dy / rock.radii[1], dz / rock.radii[2]);
    const roughness = 0.12 * Math.sin(dx * 0.14 + dz * 0.12 + rock.seed) * Math.cos(dy * 0.12 - 0.9)
        + 0.07 * Math.sin((dx + dy) * 0.27 + dz * 0.09 + rock.seed)
        + 0.03 * Math.cos(dx * 0.47 - dy * 0.43 + dz * 0.31);
    const distance = Math.min((1 - shape + roughness) * rock.shortest, rock.shelf - y - 0.5);
    return Math.floor(Math.min(1, Math.max(0, 0.5 + densityRate * distance)) * 255);
}

function distances(rock, x, y, z, size) {
    const origin = [x, y, z];
    let nearestSquared = 0;
    let farthestSquared = 0;
    for (let i = 0; i < 3; i++) {
        const low = origin[i] + 0.5 - rock.center[i];
        const high = origin[i] + size - 0.5 - rock.center[i];
        const near = Math.max(low, -high, 0) / rock.radii[i];
        const far = Math.max(Math.abs(low), Math.abs(high)) / rock.radii[i];
        nearestSquared += near * near;
        farthestSquared += far * far;
    }
    return [
        Math.min((1 - Math.sqrt(farthestSquared) - distortionLimit) * rock.shortest, rock.shelf - y - size + 0.5),
        Math.min((1 - Math.sqrt(nearestSquared) + distortionLimit) * rock.shortest, rock.shelf - y - 0.5)
    ];
}

function encode(rocks) {
    const buffer = Buffer.allocUnsafe(16 * 1024 * 1024);
    let cursor = 4;
    let checksum = 0;
    buffer.writeInt32LE(tileDepth);

    function push(byte) {
        buffer[cursor++] = byte;
        checksum = Math.imul(checksum ^ byte, 257);
    }

    function leaf(value, material) {
        push(1);
        push(value);
        push(value === 0 ? 0 : material);
    }

    function visit(x, y, z, size, candidates) {
        if (candidates.length > 1) {
            candidates = candidates.filter(rock => distances(rock, x, y, z, size)[1] > -transitionDistance);
            if (!candidates.length) return leaf(0);
        }
        if (candidates.length === 1) {
            const rock = candidates[0];
            const [lower, upper] = distances(rock, x, y, z, size);
            if (upper <= -transitionDistance) return leaf(0);
            if (lower >= transitionDistance) return leaf(255, rock.material);
            if (size === 1) return leaf(density(rock, x, y, z), rock.material);
        } else if (size === 1) {
            throw new Error('Overlapping asteroids.');
        }

        push(0);
        const step = size / 2;
        for (let child = 0; child < 8; child++) {
            checksum = Math.imul(checksum ^ child, 257);
            visit(x + (child & 1) * step, y + ((child >> 1) & 1) * step, z + ((child >> 2) & 1) * step, step, candidates);
        }
    }

    visit(...rocks[0].origin, tileSize, rocks);
    buffer.writeInt32LE(checksum, cursor);
    return gzipSync(buffer.subarray(0, cursor + 4), { level: 7 });
}

function legacyOreRoots(rock) {
    const candidates = [];
    for (let x = rock.min[0]; x <= rock.max[0]; x += 2) {
        for (let y = rock.min[1]; y <= rock.max[1]; y += 2) {
            for (let z = rock.min[2]; z <= rock.max[2]; z += 2) {
                const value = density(rock, x, y, z);
                if (value < 150 || value > 228 || !adjacent.some(([a, b, c]) => density(rock, x + a, y + b, z + c) < 127)) {
                    continue;
                }
                const order = oreOrder(rock, x, y, z);
                candidates.push({ x, y, z, order, distance: Infinity });
            }
        }
    }

    const types = Object.entries(rock.ores).flatMap(([ore, count]) => Array(count).fill(ore));
    const chosen = [];
    while (chosen.length < types.length) {
        let best = null;
        for (const candidate of candidates) {
            if (best === null || candidate.distance > best.distance ||
                (candidate.distance === best.distance && candidate.order < best.order)) best = candidate;
        }
        if (best === null || best.distance < 64) throw new Error(`Not enough exposed ore roots on ${rock.name}.`);
        chosen.push({ ...best, ore: types[chosen.length] });
        for (const candidate of candidates) {
            const square = (candidate.x - best.x) ** 2 + (candidate.y - best.y) ** 2 + (candidate.z - best.z) ** 2;
            candidate.distance = Math.min(candidate.distance, square);
        }
    }
    return chosen;
}

function distanceSquared(first, second) {
    return (first.x - second.x) ** 2 + (first.y - second.y) ** 2 + (first.z - second.z) ** 2;
}

function voxelKey(x, y, z) {
    return `${x},${y},${z}`;
}

function reserveLegacyRoots(legacyRoots) {
    // The original veins can branch up to three voxels in any direction. Reserve their full
    // possible footprint so that all old seeds and saved minables remain independent of new ore.
    const occupied = new Set();
    for (const root of legacyRoots) {
        for (let x = root.x - legacyBranchRadius; x <= root.x + legacyBranchRadius; x++) {
            for (let y = root.y - legacyBranchRadius; y <= root.y + legacyBranchRadius; y++) {
                for (let z = root.z - legacyBranchRadius; z <= root.z + legacyBranchRadius; z++) {
                    occupied.add(voxelKey(x, y, z));
                }
            }
        }
    }

    return occupied;
}

function orePatchLayout(rock, legacyRoots) {
    const occupied = reserveLegacyRoots(legacyRoots);
    const [centerX, centerY, centerZ] = rock.center;
    const sectors = Array.from({ length: 8 }, () => []);
    for (let x = rock.min[0]; x <= rock.max[0]; x++) {
        for (let y = rock.min[1]; y <= rock.max[1]; y++) {
            for (let z = rock.min[2]; z <= rock.max[2]; z++) {
                const value = density(rock, x, y, z);
                if (value < solidDensity || value > exposedDensity || occupied.has(voxelKey(x, y, z))) continue;

                let outward = null;
                let lowest = 127;
                for (const [dx, dy, dz] of adjacent) {
                    const next = density(rock, x + dx, y + dy, z + dz);
                    if (next < lowest) {
                        lowest = next;
                        outward = [dx, dy, dz];
                    }
                }
                if (!outward) continue;

                const sector = (x >= centerX ? 1 : 0) | (y >= centerY ? 2 : 0) | (z >= centerZ ? 4 : 0);
                sectors[sector].push({ x, y, z, outward, order: oreOrder(rock, x, y, z) });
            }
        }
    }

    const surface = sectors.flat();
    const patches = [];
    const types = Object.keys(rock.ores);
    for (const sector of sectors) {
        // Every quadrant on the upper and lower hemisphere has every local ore type.
        for (const ore of types) {
            let anchor = null;
            let clearance = 0;
            for (const candidate of sector) {
                if (occupied.has(voxelKey(candidate.x, candidate.y, candidate.z))) continue;
                const separation = patches.reduce((nearest, patch) => Math.min(nearest, distanceSquared(candidate, patch)), Infinity);
                if (!anchor || separation > clearance || (separation === clearance && candidate.order < anchor.order)) {
                    anchor = candidate;
                    clearance = separation;
                }
            }
            if (!anchor || clearance < 36) throw new Error(`${rock.name} does not have room for an exposed ${ore} seam.`);

            const local = surface.filter(candidate => distanceSquared(candidate, anchor) <= patchRadiusSquared &&
                !occupied.has(voxelKey(candidate.x, candidate.y, candidate.z)));
            local.sort((first, second) => distanceSquared(first, anchor) - distanceSquared(second, anchor) || first.order - second.order);
            const exposed = local.slice(0, patchSurfaceCount);
            if (exposed.length < 6) throw new Error(`${rock.name} has a sparse exposed ${ore} seam.`);
            const voxels = [];
            function add(x, y, z) {
                const key = voxelKey(x, y, z);
                if (occupied.has(key)) return;
                occupied.add(key);
                voxels.push([x, y, z]);
            }
            for (const { x, y, z } of exposed) add(x, y, z);

            // Carry a subset of the visible seam's strands several meters inward.
            for (const { x, y, z, outward: [dx, dy, dz] } of exposed) {
                if (voxels.length >= exposed.length + 32) break;
                for (let depth = 1; depth <= 6; depth++) {
                    const deeper = [x - dx * depth, y - dy * depth, z - dz * depth];
                    const value = density(rock, ...deeper);
                    if (value < solidDensity) break;
                    if (value >= 192) add(...deeper);
                }
            }
            const { x, y, z } = anchor;
            // Pinched ridges can block the straight strands. Follow the closest pocket of
            // solid rock beneath that seam before the patch runs into a neighboring deposit.
            if (voxels.length < exposed.length + 18) {
                const pocket = [];
                const radius = 8;
                for (let a = x - radius; a <= x + radius; a++) {
                    for (let b = y - radius; b <= y + radius; b++) {
                        for (let c = z - radius; c <= z + radius; c++) {
                            const square = distanceSquared(anchor, { x: a, y: b, z: c });
                            if (square <= radius ** 2 && !occupied.has(voxelKey(a, b, c)) && density(rock, a, b, c) >= 220) {
                                pocket.push({ a, b, c, square });
                            }
                        }
                    }
                }
                pocket.sort((first, second) => first.square - second.square);
                for (const { a, b, c } of pocket.slice(0, exposed.length + 18 - voxels.length)) add(a, b, c);
            }
            if (voxels.length < exposed.length + 9 || voxels.length > 254) {
                throw new Error(`${rock.name} has an invalid native ${ore} vein size (${voxels.length - exposed.length} deeper voxels near ${x},${y},${z}).`);
            }
            patches.push(packedPatch(anchor, ore, `MillerTideAsteroid${ore}`, voxels, exposed.length));
        }
    }
    // Never let an ice placement alter the order or position of a published metal seam.
    addIceClusters(rock, surface, patches, occupied);
    return patches;
}

function packedPatch({ x, y, z }, ore, veinId, voxels, exposedCount) {
    const packed = Buffer.from(voxels.flatMap(([a, b, c]) => [127 + a - x, 127 + b - y, 127 + c - z])).toString('base64');
    return { x, y, z, ore, veinId, packed, voxels, exposedCount };
}

// Every variety has an upper-face outcrop. Oxite, and sometimes volatiles, also occur underneath.
export function iceClustersFor(rock) {
    const varieties = iceFor(rock);
    const extra = varieties.filter(item => item.kind === 'standard' &&
        (item.type === 'Oxite' || (item.type === 'Volatiles' && (rock.seed & 2))));
    return [...varieties, ...extra];
}

function addIceClusters(rock, surface, patches, occupied) {
    const candidates = surface.filter(({ x, y, z, outward: [dx, dy, dz] }) =>
        !occupied.has(voxelKey(x, y, z)) && density(rock, x - 3 * dx, y - 3 * dy, z - 3 * dz) >= 220);
    const placed = new Set();
    for (const item of iceClustersFor(rock)) {
        const upper = !placed.has(item.id);
        const anchors = candidates.filter(({ x, y, z }) => (upper ? y > rock.center[1] : y < rock.center[1]) &&
            !occupied.has(voxelKey(x, y, z)));
        for (const candidate of anchors) {
            candidate.clearance = patches.reduce((nearest, patch) =>
                Math.min(nearest, distanceSquared(candidate, patch)), Infinity);
        }
        anchors.sort((a, b) => b.clearance - a.clearance || a.order - b.order);
        let cluster;
        for (const anchor of anchors) {
            if (anchor.clearance < 64) break;
            cluster = growIceCluster(rock, item, anchor, surface, occupied);
            if (cluster) break;
        }
        if (!cluster) throw new Error(`No connected ${item.label} outcrop fits on ${rock.name}.`);
        for (const voxel of cluster.voxels) occupied.add(voxelKey(...voxel));
        patches.push(cluster);
        placed.add(item.id);
    }
}

function growIceCluster(rock, item, anchor, surface, occupied) {
    // Stock ice and oxite spread along the surface. Volatiles run farther into the rock.
    // Use the local face normal instead of seeking world +Y on an irregular orbital body.
    const broad = item.type === 'Ice' || item.type === 'Oxite';
    const depth = item.type === 'Volatiles' ? 5 : broad ? 2 : 3;
    const target = (broad ? 11 : 8) + anchor.order % 4;
    const local = surface.filter(p => distanceSquared(p, anchor) <= 25 && !occupied.has(voxelKey(p.x, p.y, p.z)));
    local.sort((a, b) => distanceSquared(a, anchor) - distanceSquared(b, anchor) || a.order - b.order);

    // Grow through the same 26 neighbours as a native vein. A failed trial reserves no voxels.
    const exposed = [anchor];
    for (let i = 0; i < exposed.length && exposed.length < target; i++) {
        for (const p of local) {
            if (distanceSquared(p, exposed[i]) > 3 || exposed.includes(p)) continue;
            exposed.push(p);
            if (exposed.length === target) break;
        }
    }
    if (exposed.length < 7) return null;
    const voxels = exposed.map(({ x, y, z }) => [x, y, z]);
    const used = new Set(voxels.map(p => voxelKey(...p)));
    const deepTarget = (depth === 5 ? 20 : 12) + (anchor.order >>> 4) % 5;
    for (const { x, y, z, outward: [dx, dy, dz] } of exposed) {
        for (let i = 1; i <= depth; i++) {
            const next = [x - dx * i, y - dy * i, z - dz * i];
            const key = voxelKey(...next);
            if (occupied.has(key) || density(rock, ...next) < 192) break;
            if (used.has(key)) continue;
            used.add(key);
            voxels.push(next);
            if (voxels.length === exposed.length + deepTarget) break;
        }
        if (voxels.length >= exposed.length + deepTarget) break;
    }
    if (voxels.length < exposed.length + 10) return null;
    return { ...packedPatch(anchor, item.type, item.id, voxels, exposed.length), ice: true };
}

function oreOrder(rock, x, y, z) {
    return (Math.imul(x ^ rock.seed, 73856093) ^ Math.imul(y, 19349663) ^ Math.imul(z, 83492791)) >>> 0;
}

function layoutSource(fields) {
    const tiles = [...fieldTiles(fields).keys()];
    const checksums = tiles.map(id => fields.find(rock => rock.tile === id).checksum).join(', ');
    const vectors = key => fields.map(rock => `        new Vector3Int(${rock[key].join(', ')}),`).join('\n');
    const sites = fields.map(rock => `        ("${rock.name}", "${rock.profile}"),`).join('\n');
    const boxes = fields.map(rock => {
        const center = rock.min.map((low, i) => (low + rock.max[i]) / 2);
        const width = rock.min.map((low, i) => rock.max[i] - low);
        return `        new Bounds(new Vector3(${center.map(value => value + 'f').join(', ')}), new Vector3(${width.map(value => value + 'f').join(', ')})),`;
    }).join('\n');
    const deposits = fields.flatMap(rock => rock.deposits.map(({ x, y, z, ore }) =>
        `        (new Vector3Int(${x}, ${y}, ${z}), "MillerTideAsteroid${ore}"),`)).join('\n');
    const orePatches = fields.map(rock => [`        // ${rock.name}`,
        ...rock.patches.map(({ x, y, z, veinId, packed }) =>
            `        (new Vector3Int(${x}, ${y}, ${z}), "${veinId}", "${packed}"),`)].join('\n')).join('\n');
    return `// Generated by tools/OrbitalAsteroids.mjs via tools/BuildWorld.mjs.
using UnityEngine;

namespace MillersTide;

internal static class TideAsteroidLayout
{
    internal static readonly int[] Tiles = { ${tiles.join(', ')} };
    internal static readonly int[] TileChecksums = { ${checksums} };
    internal static readonly int[] PreviousTileChecksums = { ${tiles.map(tile => previousChecksums[tile]).join(', ')} };

    // One entry per rock in matching order, independent of terrain tile indices.
    internal static readonly (string Name, string ProfileId)[] DeepSites =
    {
${sites}
    };

    internal static readonly Vector3Int[] Centers =
    {
${vectors('center')}
    };

    internal static readonly Vector3Int[] Radii =
    {
${vectors('radii')}
    };

    internal static readonly Bounds[] Fields =
    {
${boxes}
    };

    internal static readonly (Vector3Int Position, string VeinId)[] LegacyDeposits =
    {
${deposits}
    };

    // Vein voxel positions are packed as native Minable local XYZ bytes relative to the root.
    internal static readonly (Vector3Int Root, string VeinId, string PackedOffsets)[] OrePatches =
    {
${orePatches}
    };
}
`;
}

function surveyXml(fields) {
    const profiles = fields.map(rock => {
        // Give each ore the same share as its authored roots. Round once in
        // basis points and assign the rounding remainder to the last ore.
        const counts = Object.entries(rock.ores);
        const total = counts.reduce((sum, [, count]) => sum + count, 0);
        let remaining = 10000;
        const mix = counts.map(([ore, count], i) => {
            const units = i === counts.length - 1 ? remaining : Math.round(10000 * count / total);
            remaining -= units;
            return `${ore}="${(units / 10000).toFixed(4)}"`;
        }).join(' ');
        return `  <DeepMinables Id="${rock.profile}">
    <Quantity Min="10" Max="12" />
    <Time Min="100" Max="120" />
    <ReagentMix ${mix} />
  </DeepMinables>`;
    });
    return `<?xml version="1.0" encoding="utf-8"?>
<GameData>
  <!-- Generated by tools/OrbitalAsteroids.mjs. Looked up by site ID, outside the planet's survey regions. -->
${profiles.join('\n')}
</GameData>
`;
}

function populateRocks(rocks, bytes) {
    const checksum = bytes.readInt32LE(bytes.length - 4);
    for (const rock of rocks) {
        rock.checksum = checksum;
        rock.deposits = legacyOreRoots(rock);
        rock.patches = orePatchLayout(rock, rock.deposits);
    }
}

export function buildAsteroidTerrain(terrainDirectory, layoutPath, profilesPath) {
    const fields = buildField();
    const files = new Map();
    for (const [id, rocks] of fieldTiles(fields)) {
        const tile = encode(rocks);
        populateRocks(rocks, gunzipSync(tile));
        files.set(id, tile);
    }
    for (const [id, tile] of files) writeFileSync(join(terrainDirectory, `Terrain${id}.dat`), tile);
    writeFileSync(layoutPath, layoutSource(fields), 'utf8');
    writeFileSync(profilesPath, surveyXml(fields), 'utf8');
}

function verifyTileSamples(rocks, bytes) {
    const samples = new Map();
    const lookup = (x, y, z) => `${x},${y},${z}`;
    function add(x, y, z) {
        samples.set(lookup(x, y, z), { x, y, z, value: undefined });
    }
    for (const rock of rocks) {
        add(...rock.center);
        for (const { x, y, z } of rock.deposits) {
            add(x, y, z);
            for (const [a, b, c] of adjacent) add(x + a, y + b, z + c);
        }
        for (const patch of rock.patches) {
            for (const [x, y, z] of patch.voxels) add(x, y, z);
            for (const [x, y, z] of patch.voxels.slice(0, patch.exposedCount)) {
                for (const [a, b, c] of adjacent) add(x + a, y + b, z + c);
            }
        }
    }

    let cursor = 4;
    const solidVolumes = new Map(rocks.map(rock => [rock, 0]));
    function visit(x, y, z, size, points) {
        const kind = bytes.readUInt8(cursor++);
        if (kind === 1) {
            const value = bytes.readUInt8(cursor++);
            const material = bytes.readUInt8(cursor++);
            const owner = value === 0 ? null : rocks.find(({ min, max }) =>
                x >= min[0] && x < max[0] && y >= min[1] && y < max[1] && z >= min[2] && z < max[2]);
            if (value === 0 ? material !== 0 : owner?.material !== material)
                throw new Error(`Invalid material or location at (${x}, ${y}, ${z}).`);
            if (value >= solidDensity) solidVolumes.set(owner, solidVolumes.get(owner) + size ** 3);
            for (const point of points) point.value = value;
            return;
        }
        if (kind !== 0 || size === 1) throw new Error(`Invalid terrain node in tile ${rocks[0].tile}.`);
        const step = size / 2;
        const groups = Array.from({ length: 8 }, () => []);
        for (const point of points) {
            const child = (point.x >= x + step ? 1 : 0) | (point.y >= y + step ? 2 : 0) | (point.z >= z + step ? 4 : 0);
            groups[child].push(point);
        }
        for (let child = 0; child < 8; child++) {
            visit(x + (child & 1) * step, y + ((child >> 1) & 1) * step,
                z + ((child >> 2) & 1) * step, step, groups[child]);
        }
    }

    const tile = rocks[0].tile;
    if (bytes.readInt32LE(0) !== tileDepth) throw new Error(`Invalid orbital tile depth in tile ${tile}.`);
    visit(...rocks[0].origin, tileSize, [...samples.values()]);
    if (cursor !== bytes.length - 4 || [...samples.values()].some(sample => sample.value === undefined))
        throw new Error(`Incomplete orbital tile ${tile}.`);
    for (const rock of rocks) {
        if (solidVolumes.get(rock) < 30000 || samples.get(lookup(...rock.center)).value !== 255)
            throw new Error(`Missing or invalid solid terrain on ${rock.name}.`);
        verifyOreSamples(rock, samples, lookup);
    }
}

function verifyOreSamples(rock, samples, lookup) {
    const occupied = reserveLegacyRoots(rock.deposits);
    const ice = rock.patches.filter(patch => patch.ice);
    const expected = iceClustersFor(rock);
    if (ice.length !== expected.length || ice.some((patch, i) => patch.veinId !== expected[i].id) ||
        iceFor(rock).some(item => !ice.some(patch => patch.veinId === item.id && patch.y > rock.center[1]))) {
        throw new Error(`Missing an upper-face ice outcrop or incorrect ice inventory on ${rock.name}.`);
    }
    for (const { x, y, z } of rock.deposits) {
        const exposed = adjacent.some(([a, b, c]) => samples.get(lookup(x + a, y + b, z + c)).value < 127);
        if (samples.get(lookup(x, y, z)).value < 128 || !exposed) {
            throw new Error(`Unreachable ore root on ${rock.name} at (${x}, ${y}, ${z}).`);
        }
    }
    for (const patch of rock.patches) {
        const packed = Buffer.from(patch.packed, 'base64');
        const root = [patch.x, patch.y, patch.z];
        if (packed.length !== patch.voxels.length * 3 || patch.voxels.length > 254 ||
            patch.voxels[0].some((value, axis) => value !== root[axis])) {
            throw new Error(`Invalid native positions for ${patch.veinId} on ${rock.name}.`);
        }
        if (patch.ice && (patch.exposedCount < 7 || patch.voxels.length < patch.exposedCount + 10)) {
            throw new Error(`Too little surface or buried ice for ${patch.veinId} on ${rock.name}.`);
        }
        for (const [index, [x, y, z]] of patch.voxels.entries()) {
            const key = lookup(x, y, z);
            if (occupied.has(key) || [x, y, z].some((value, axis) =>
                value !== root[axis] + packed[index * 3 + axis] - 127)) {
                throw new Error(`Overlapping or incorrectly packed deposit on ${rock.name} at ${key}.`);
            }
            occupied.add(key);
            // Ice grows from its anchor, so each successive voxel must touch an earlier one.
            if (patch.ice && index > 0 && !patch.voxels.some(([a, b, c], i) =>
                i < index && Math.max(Math.abs(x - a), Math.abs(y - b), Math.abs(z - c)) === 1)) {
                throw new Error(`Disconnected ${patch.veinId} on ${rock.name} at ${key}.`);
            }
            const value = samples.get(lookup(x, y, z)).value;
            if (index < patch.exposedCount) {
                const exposed = adjacent.some(([a, b, c]) => samples.get(lookup(x + a, y + b, z + c)).value < 127);
                if (value < solidDensity || value > exposedDensity || !exposed) {
                    throw new Error(`${rock.name} has an unreachable ${patch.ore} surface voxel at (${x}, ${y}, ${z}).`);
                }
            } else if (value < 192) {
                throw new Error(`${rock.name} has a detached ${patch.ore} deposit at (${x}, ${y}, ${z}).`);
            }
        }
    }
}

// Saved metal veins use these original root coordinates, type IDs and packed offsets.
// Hash the pre-ice layout independently of any changes to generated C# formatting.
function verifyPublishedMetals(fields) {
    const hash = createHash('sha256');
    for (const rock of fields) {
        for (const { x, y, z, ore } of rock.deposits) hash.update(`${x},${y},${z},MillerTideAsteroid${ore},\n`);
    }
    for (const rock of fields) {
        for (const { x, y, z, veinId, packed, ice } of rock.patches) {
            if (!ice) hash.update(`${x},${y},${z},${veinId},${packed}\n`);
        }
    }
    if (hash.digest('hex') !== '2c003158cbbb43cd7914d52c60b276caf2b8ab7d79661d088c51103992e03af9') {
        throw new Error('Published asteroid metal roots or seams changed.');
    }
}

export function verifyAsteroidTerrain(terrainDirectory, layoutPath, profilesPath) {
    const fields = buildField();
    const tiles = fieldTiles(fields);
    for (const [id, rocks] of tiles) {
        const original = gunzipSync(encode([rocks[0]]));
        if (original.readInt32LE(original.length - 4) !== previousChecksums[id])
            throw new Error(`Original asteroid in tile ${id} moved or changed.`);
        const bytes = gunzipSync(readFileSync(join(terrainDirectory, `Terrain${id}.dat`)));
        const expected = gunzipSync(encode(rocks));
        if (!bytes.equals(expected)) throw new Error(`Orbital terrain tile ${id} differs from its authored asteroids.`);
        populateRocks(rocks, bytes);
        verifyTileSamples(rocks, bytes);
    }
    verifyPublishedMetals(fields);
    if (readFileSync(profilesPath, 'utf8').replace(/\r\n/g, '\n') !== surveyXml(fields)) {
        throw new Error('The asteroid deep mining profiles do not match their ore fields.');
    }
    if (readFileSync(layoutPath, 'utf8').replace(/\r\n/g, '\n') !== layoutSource(fields)) {
        throw new Error('The asteroid layout, native terrain checksums or ore seams are out of sync.');
    }
    const metals = fields.map(rock => rock.patches.filter(patch => !patch.ice));
    const surfaceCounts = metals.map(patches => patches.reduce((count, patch) => count + patch.exposedCount, 0));
    const deepCounts = metals.map(patches => patches.reduce((count, patch) => count + patch.voxels.length - patch.exposedCount, 0));
    console.log(`Asteroid ores per rock: ${Math.min(...surfaceCounts)}–${Math.max(...surfaceCounts)} shallow voxels, ${Math.min(...deepCounts)}–${Math.max(...deepCounts)} deeper voxels, ${Math.min(...fields.map(rock => Object.keys(rock.ores).length))}–${Math.max(...fields.map(rock => Object.keys(rock.ores).length))} distinct ores.`);
    const ice = fields.flatMap(rock => rock.patches.filter(patch => patch.ice));
    console.log(`Verified ${ice.length} connected ice clusters across ${new Set(ice.map(patch => patch.veinId)).size} ice varieties.`);
    console.log(`Verified ${fields.length} physical asteroids and their deep mining profiles.`);
    return tiles.size;
}
