import { readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { gunzipSync } from 'node:zlib';
import { terrainTileIndex, tileDepth, tileSize, worldSize } from './OrbitalAsteroids.mjs';

const terrain = fileURLToPath(new URL('../Mod/GameData/Worlds/MillerTide/Terrain/', import.meta.url));
const layout = fileURLToPath(new URL('../runtime/TideShorelineLayout.Generated.cs', import.meta.url));
const seaLevel = 18;
const crestHeight = 210;
const surfaceDensity = 127;
const meshOffset = 0.499;
const sampleSpacing = 2;
const radius = worldSize / 2;
const playableRadius = radius - 64;
const samplesPerSide = worldSize / sampleSpacing;
// Seed a flood fill on each landmass. High Bench and its causeway are connected.
const islands = [
    { name: 'Landing Shelf', x: 0, z: 0, landing: true },
    { name: 'High Bench', x: 446, z: -278, landing: true },
    { name: 'Outer Ridge', x: -588, z: 305, landing: true },
    { name: 'Outer Shoal', x: 670, z: 633, landing: false },
    { name: 'Far Watch', x: -1330, z: -1280, landing: true },
    { name: 'Last Light', x: 1320, z: 1330, landing: true }
];
const patchesPerIsland = 9;
const positionsPerPatch = 24;
const patchRadius = 13;
const patchSpacingSquared = (2 * patchRadius) ** 2;
const positionSpacingSquared = sampleSpacing ** 2;
const directions = [[1, 0], [0, 1], [-1, 0], [0, -1], [1, 1], [-1, 1], [-1, -1], [1, -1]];
const salvageShoreReach = 26;
const salvageShoreElevation = seaLevel + 2.75;
const salvageBeachSpacingSquared = 64 ** 2;
const salvageBeachCount = 8;
const salvagePositionsPerBeach = 6;

function sampleIndex(x, z) {
    return ((z + radius) / sampleSpacing) * samplesPerSide + (x + radius) / sampleSpacing;
}

function loadSurface() {
    const heights = new Float32Array(samplesPerSide ** 2);
    heights.fill(-Infinity);
    const solidDensity = new Uint8Array(heights.length);
    const tilesPerSide = worldSize / tileSize;

    for (let tileZ = 0; tileZ < tilesPerSide; tileZ++) {
        for (let tileX = 0; tileX < tilesPerSide; tileX++) {
            const tile = terrainTileIndex(tileX, tileZ);
            const bytes = gunzipSync(readFileSync(join(terrain, `Terrain${tile}.dat`)));
            if (bytes.readInt32LE(0) !== tileDepth) throw new Error(`Unexpected depth in terrain tile ${tile}.`);
            let cursor = 4;

            function readNode(x, y, z, size) {
                const kind = bytes[cursor++];
                if (kind === 0 && size > 1) {
                    const step = size / 2;
                    for (let child = 0; child < 8; child++) {
                        readNode(x + (child & 1) * step, y + ((child >> 1) & 1) * step,
                            z + ((child >> 2) & 1) * step, step);
                    }
                    return;
                }
                if (kind !== 1) throw new Error(`Invalid voxel in terrain tile ${tile}.`);

                const density = bytes[cursor];
                cursor += 2;
                if (y + size <= seaLevel - 1 || y > seaLevel + crestHeight ||
                    x % sampleSpacing !== 0 || z % sampleSpacing !== 0) return;

                // A fixed X/Z column visits its octants from bottom to top.
                // Keep the highest solid-to-air transition without expanding the octree into vertical layers.
                const samplesWide = Math.ceil(size / sampleSpacing);
                for (let row = z; row < z + size; row += sampleSpacing) {
                    const start = sampleIndex(x, row);
                    const end = start + samplesWide;
                    if (density >= surfaceDensity) {
                        solidDensity.fill(density, start, end);
                    } else {
                        for (let index = start; index < end; index++) {
                            const below = solidDensity[index];
                            if (below < surfaceDensity) continue;
                            heights[index] = y - 1 + meshOffset + (below - surfaceDensity) / (below - density);
                            solidDensity[index] = 0;
                        }
                    }
                }
            }

            readNode(tileX * tileSize - radius, 0, tileZ * tileSize - radius, tileSize);
            if (cursor !== bytes.length - 4) throw new Error(`Unexpected length of terrain tile ${tile}.`);
        }
    }

    return (x, z) => {
        const index = sampleIndex(x, z);
        return solidDensity[index] >= surfaceDensity ? Infinity : heights[index];
    };
}

function isDryGround(height, x, y, z) {
    if (y < seaLevel + 0.9 || y >= seaLevel + crestHeight - 0.5) return false;
    for (const [dx, dz] of directions) {
        const neighbor = height(x + sampleSpacing * dx, z + sampleSpacing * dz);
        if (neighbor < seaLevel + 0.2 || Math.abs(neighbor - y) > 1.05) return false;
    }
    return true;
}

function isSalvageShore(height, { x, y, z }) {
    if (y > salvageShoreElevation) return false;
    return directions.some(([dx, dz]) => {
        for (let step = sampleSpacing; step <= salvageShoreReach; step += sampleSpacing) {
            const waterHeight = height(x + dx * step, z + dz * step);
            if (waterHeight < seaLevel) return true;
        }
        return false;
    });
}

function distanceSquared(first, second) {
    return (first.x - second.x) ** 2 + (first.z - second.z) ** 2;
}

function positionOrder(x, z) {
    const seed = Math.imul(x, 0xcd9e8d57) ^ Math.imul(z, 0xd2511f53);
    return Math.imul(seed ^ (seed >>> 16), 0x9e3779b1) >>> 0;
}

function position(x, y, z) {
    return { x, y, z, order: positionOrder(x, z), separation: Infinity };
}

function nearbyPositions(anchor, sites, height, desired = positionsPerPatch) {
    const nearby = [];
    const area = sites[sampleIndex(anchor.x, anchor.z)];
    const reach = Math.floor(patchRadius / sampleSpacing) * sampleSpacing;
    for (let dz = -reach; dz <= reach; dz += sampleSpacing) {
        for (let dx = -reach; dx <= reach; dx += sampleSpacing) {
            if (dx ** 2 + dz ** 2 > patchRadius ** 2) continue;
            const x = anchor.x + dx;
            const z = anchor.z + dz;
            if (Math.abs(x) >= playableRadius || Math.abs(z) >= playableRadius || sites[sampleIndex(x, z)] !== area) continue;
            nearby.push(position(x, height(x, z), z));
        }
    }

    const patch = [anchor];
    while (patch.length < desired) {
        let next;
        let clearance = positionSpacingSquared;
        for (const site of nearby) {
            site.separation = Math.min(site.separation, distanceSquared(patch[patch.length - 1], site));
            if (site.separation < clearance || (next && site.separation === clearance && site.order >= next.order)) continue;
            clearance = site.separation;
            next = site;
        }
        if (!next) return null;
        patch.push(next);
    }
    return patch;
}

function findSalvageBeaches(candidates, height) {
    const coastMask = new Uint8Array(samplesPerSide ** 2);
    const shoreCandidates = candidates.filter(site => {
        if (!isSalvageShore(height, site)) return false;
        coastMask[sampleIndex(site.x, site.z)] = 1;
        return true;
    });
    // Each selectable island gets a rotating salvage beach.
    const areas = [
        { x: 0, z: 0, radius: 200 },
        { x: 446, z: -278, radius: 310 },
        { x: -588, z: 305, radius: 285 },
        { x: -1330, z: -1280, radius: 230 },
        { x: 1320, z: 1330, radius: 250 }
    ];
    return areas.map(area => {
        const pool = shoreCandidates.filter(site => distanceSquared(site, area) < area.radius ** 2)
            .map(site => ({ ...site, separation: Infinity }));
        const beaches = [];
        while (beaches.length < salvageBeachCount) {
            let anchor;
            for (const option of pool) {
                if (option.separation < salvageBeachSpacingSquared) continue;
                if (!anchor || option.separation > anchor.separation ||
                    (option.separation === anchor.separation && option.order < anchor.order)) anchor = option;
            }
            if (!anchor) break;
            const beach = nearbyPositions(anchor, coastMask, height, salvagePositionsPerBeach);
            if (!beach) {
                anchor.separation = -Infinity;
                continue;
            }
            beaches.push(beach);
            for (const option of pool) option.separation = Math.min(option.separation, distanceSquared(option, anchor));
        }
        if (beaches.length < 4) throw new Error(`Too few salvage beaches near the landing area at ${area.x}, ${area.z}.`);
        return beaches;
    });
}

function labelIslands(height) {
    const labels = new Uint8Array(samplesPerSide ** 2);
    for (const [index, island] of islands.entries()) {
        const pending = [];
        function visit(x, z) {
            const sample = sampleIndex(x, z);
            if (Math.abs(x) >= playableRadius || Math.abs(z) >= playableRadius ||
                labels[sample] || height(x, z) <= seaLevel) return;
            labels[sample] = index + 1;
            pending.push(x, z);
        }
        visit(Math.round(island.x / sampleSpacing) * sampleSpacing, Math.round(island.z / sampleSpacing) * sampleSpacing);
        if (!pending.length) throw new Error(`${island.name} has no distinct landmass.`);
        while (pending.length) {
            const z = pending.pop();
            const x = pending.pop();
            visit(x + sampleSpacing, z);
            visit(x - sampleSpacing, z);
            visit(x, z + sampleSpacing);
            visit(x, z - sampleSpacing);
        }
    }
    return labels;
}

function islandPatches(island, pool, sites, height) {
    // Put the first patch near the landing, then maximize distance from all chosen patches.
    const patches = [];
    while (patches.length < patchesPerIsland) {
        let anchor;
        for (const site of pool) {
            if (site.separation <= patchSpacingSquared) continue;
            if (!anchor || (patches.length === 0
                ? distanceSquared(site, island) < distanceSquared(anchor, island)
                : site.separation > anchor.separation ||
                    (site.separation === anchor.separation && site.order < anchor.order))) anchor = site;
        }
        if (!anchor) throw new Error(`Only ${patches.length} patches fit on ${island.name}.`);
        const patch = nearbyPositions(anchor, sites, height);
        if (!patch) {
            anchor.separation = -Infinity;
            continue;
        }
        patches.push(patch);
        for (const site of pool) site.separation = Math.min(site.separation, distanceSquared(site, anchor));
    }
    return patches;
}

function createLayout() {
    const height = loadSurface();
    const tilesPerSide = worldSize / tileSize;
    const sites = labelIslands(height);
    const candidates = [];
    const pools = islands.map(() => []);
    function tileIndex({ x, z }) {
        return Math.floor((z + radius) / tileSize) * tilesPerSide + Math.floor((x + radius) / tileSize);
    }

    for (let z = -playableRadius + sampleSpacing; z < playableRadius; z += sampleSpacing) {
        for (let x = -playableRadius + sampleSpacing; x < playableRadius; x += sampleSpacing) {
            const y = height(x, z);
            const index = sampleIndex(x, z);
            if (!isDryGround(height, x, y, z)) {
                sites[index] = 0;
                continue;
            }
            const area = sites[index] - 1;
            if (area < 0) throw new Error(`Unmapped dry ground at ${x}, ${z}.`);
            const site = position(x, y, z);
            // Keep the salvage generator's original candidate set independent of forage quotas.
            if (Math.hypot(x, z) >= 32) candidates.push(site);
            const island = islands[area];
            const distance = island.landing ? distanceSquared(site, island) : Infinity;
            if (distance < 28 ** 2) sites[index] = 0;
            if (distance >= 32 ** 2) pools[area].push(site);
        }
    }
    const patches = islands.flatMap((island, area) => islandPatches(island, pools[area], sites, height));
    const coveredTiles = new Set(patches.flat().map(tileIndex));
    const missedTiles = [...new Set(candidates.map(tileIndex))].filter(tile => !coveredTiles.has(tile)).length;
    if (missedTiles) throw new Error(`${missedTiles} terrain tile(s) have eligible dry ground but no forage sites.`);

    const salvage = findSalvageBeaches(candidates, height);

    function writePatches(source) {
        return source.map(patch => ['        new[]', '        {', ...patch.map(({ x, y, z }) =>
            `            new Vector3(${(x + meshOffset).toFixed(3)}f, ${y.toFixed(3)}f, ${(z + meshOffset).toFixed(3)}f),`), '        },'].join('\n')).join('\n');
    }

    const content = `// Generated by tools/ShorelineForage.mjs from Miller's Tide surface terrain tiles.
using UnityEngine;

namespace MillersTide;

internal static class TideShorelineLayout
{
    // Contiguous patch groups in island order. Each patch has two alternating pools of dry sites.
    internal const int PatchesPerIsland = ${patchesPerIsland};
    internal const int SitesPerPatch = ${positionsPerPatch};
    internal static readonly Vector3[][] Patches =
    {
${islands.map((island, i) => `        // ${island.name}\n${writePatches(patches.slice(i * patchesPerIsland, (i + 1) * patchesPerIsland))}`).join('\n')}
    };

    // Each landing area has a rotating set of beaches, with alternate drop points if terrain is edited.
    internal static readonly Vector3[][][] SalvageAreas =
    {
${salvage.map(area => `        new[]\n        {\n${writePatches(area).replace(/^/gm, '    ')}\n        },`).join('\n')}
    };
}
`;
    const allSites = patches.flat();
    if (new Set(allSites.map(site => sampleIndex(site.x, site.z))).size !== allSites.length)
        throw new Error('Overlapping forage sites.');
    const elevations = allSites.map(site => site.y);
    console.log(`Scanned ${tilesPerSide ** 2} surface tiles. Mapped ${patches.length} patches across ${coveredTiles.size} land tiles, elevations ${Math.min(...elevations).toFixed(1)}–${Math.max(...elevations).toFixed(1)} m.`);
    for (const [i, island] of islands.entries()) {
        const group = patches.slice(i * patchesPerIsland, (i + 1) * patchesPerIsland);
        if (group.flat().some(site => sites[sampleIndex(site.x, site.z)] !== i + 1))
            throw new Error(`Invalid dry ground in ${island.name}.`);
        console.log(`${island.name}: ${group.length} patches, ${group.flat().length} sites.`);
    }
    console.log(`Rotating salvage beaches by landing area: ${salvage.map(area => area.length).join(', ')}.`);
    return content;
}

const output = createLayout();
if (process.argv.includes('--verify')) {
    if (readFileSync(layout, 'utf8').replace(/\r\n/g, '\n') !== output) throw new Error('Generated forage layout is out of date.');
} else {
    writeFileSync(layout, output, 'utf8');
}
