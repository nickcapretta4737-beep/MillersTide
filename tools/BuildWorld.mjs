import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { deflateSync, gunzipSync, gzipSync } from 'node:zlib';
import { buildAsteroidTerrain, buildField, terrainTileIndex, tileDepth, tileSize, verifyAsteroidTerrain, worldSize } from './OrbitalAsteroids.mjs';
import { generateOrbitalIce } from './GenerateOrbitalIce.mjs';
import { paintOrbitalOcean } from './OrbitalOcean.mjs';

const mod = resolve(dirname(fileURLToPath(import.meta.url)), '../Mod');
const world = join(mod, 'GameData/Worlds/MillerTide');
const terrain = join(world, 'Terrain');
const textures = join(world, 'Textures');
const asteroidLayout = resolve(mod, '../runtime/TideAsteroidLayout.Generated.cs');
const asteroidProfiles = join(mod, 'GameData/MillerTideOrbitalDeep.xml');
const sea = 18;
const seabedDrop = 0.90;
const unchangedCoastalDepth = 1.65;
const fullSeabedDropDepth = 3;
const resolution = 64;
const shale = 1 | 4;
const silt = 2 | 4;
const shaleAndSilt = shale | silt;

function clamp(value, min, max) {
    return Math.min(max, Math.max(min, value));
}

function ease(value) {
    const t = clamp(value, 0, 1);
    return t * t * (3 - 2 * t);
}

function bench(x, z, centerX, centerZ, radiusX, radiusZ, flatFraction) {
    const u = (x - centerX) / radiusX;
    const v = (z - centerZ) / radiusZ;
    const radiusSquared = u * u + v * v;
    return ease((1 - radiusSquared) / (1 - flatFraction * flatFraction));
}

function originalElevation(x, z) {
    const seabed = 14.15 + 0.51 * Math.sin(0.0061 * x + 0.0037 * z)
        + 0.36 * Math.sin(0.0141 * z - 0.0036 * x)
        + 0.15 * Math.cos(0.042 * x + 0.025 * z);
    const starter = 6.25 * bench(x, z, 0, 0, 198, 118, 0.55);
    const easternBench = 55 * bench(x, z, 446, -278, 310, 180, 0.33);
    const westernBench = 42 * bench(x, z, -588, 305, 270, 170, 0.38);
    const causeway = 7.4 * bench(x, z, 212, -118, 233, 63, 0.12);
    const outerShoal = 4.3 * bench(x, z, 670, 633, 464, 160, 0.20);
    return seabed + Math.max(starter, easternBench, westernBench, causeway, outerShoal);
}

// These two footprints lie wholly in previously submerged tiles 0 and 45.
function islandLift(x, z) {
    if (x < -1024 && z < -1024) return 8 * bench(x, z, -1330, -1280, 210, 140, 0.38);
    if (x > 1024 && z > 1024) return 12 * bench(x, z, 1320, 1330, 155, 235, 0.38);
    return 0;
}

function lowerSeabed(original) {
    const depth = sea - original;
    // Preserve the shoreline, shelf, and shallow support for coastal structures.
    return original - seabedDrop * ease((depth - unchangedCoastalDepth) / (fullSeabedDropDepth - unchangedCoastalDepth));
}

function elevation(x, z) {
    return lowerSeabed(originalElevation(x, z) + islandLift(x, z));
}

// Keep lower and upper height bounds at each horizontal octree level. A cube
// wholly outside the surface band can be represented by one constant-density leaf.
function buildHeightBounds() {
    const original = new Uint16Array(worldSize * worldSize);
    const lowered = new Uint16Array(worldSize * worldSize);
    const current = new Uint16Array(worldSize * worldSize);
    const half = worldSize / 2;
    for (let z = 0; z < worldSize; z++) {
        for (let x = 0; x < worldSize; x++) {
            const index = z * worldSize + x;
            const height = originalElevation(x - half, z - half);
            original[index] = Math.round(height * resolution);
            lowered[index] = Math.round(lowerSeabed(height) * resolution);
            const lift = islandLift(x - half, z - half);
            current[index] = lift ? Math.round(lowerSeabed(height + lift) * resolution) : lowered[index];
        }
    }
    return { original: makeHeightBounds(original), lowered: makeHeightBounds(lowered), current: makeHeightBounds(current) };
}

function makeHeightBounds(samples) {
    const levels = [{ min: samples, max: samples, dimension: worldSize }];
    for (let level = 1; level <= tileDepth; level++) {
        const previous = levels[level - 1];
        const dimension = previous.dimension / 2;
        const min = new Uint16Array(dimension * dimension);
        const max = new Uint16Array(dimension * dimension);
        for (let z = 0; z < dimension; z++) {
            for (let x = 0; x < dimension; x++) {
                const a = 2 * (z * previous.dimension + x);
                const b = a + previous.dimension;
                const cell = z * dimension + x;
                min[cell] = Math.min(previous.min[a], previous.min[a + 1], previous.min[b], previous.min[b + 1]);
                max[cell] = Math.max(previous.max[a], previous.max[a + 1], previous.max[b], previous.max[b + 1]);
            }
        }
        levels.push({ min, max, dimension });
    }
    return levels;
}

function materialFor(elevationSample) {
    if (elevationSample < 15.75 * resolution) return silt;
    if (elevationSample > 17.5 * resolution) return shale;
    return shaleAndSilt;
}

// Stationeers V2 static terrain contains gzip streams. Each stream stores an
// int32 depth, the depth-first octree, then the signed int32 node checksum.
// Child indices interleave X in bit 0, Y in bit 1 and Z in bit 2.
function encodeTile(heights, easting, northing, buffer) {
    let cursor = 4;
    let checksum = 0;
    buffer.writeInt32LE(tileDepth);

    function byte(value) {
        buffer[cursor++] = value;
        checksum = Math.imul(checksum ^ value, 257);
    }

    function leaf(density, material) {
        byte(1);
        byte(density);
        byte(material);
    }

    function node(x, y, z, level, inheritedMaterial = 0) {
        const bounds = heights.current[level];
        const index = z * bounds.dimension + x;
        const minimum = bounds.min[index];
        const maximum = bounds.max[index];
        const previousMinimum = heights.lowered[level].min[index];
        const previousMaximum = heights.lowered[level].max[index];
        const originalMinimum = heights.original[level].min[index];
        const originalMaximum = heights.original[level].max[index];
        const size = 1 << level;
        const bottomSample = y * resolution + resolution / 2;
        const topSample = (y + size) * resolution - resolution / 2;
        const deepest = y + size <= 10;
        const material = inheritedMaterial || (deepest ? shale : materialFor(originalMinimum));
        const uniformMaterial = inheritedMaterial !== 0 || deepest || material === materialFor(originalMaximum);
        // A saved edit can have children beneath an original tile branch. Retain those branches
        // even when the altered base could use a single leaf, so native partner rebinding stays valid.
        const originalWasSolidLeaf = inheritedMaterial !== 0 ||
            (topSample <= originalMinimum - 2 * resolution && uniformMaterial);
        const originalWasLeaf = originalWasSolidLeaf || bottomSample >= originalMaximum + 2 * resolution;
        if (originalWasLeaf && bottomSample >= maximum + 2 * resolution) {
            leaf(0, 0);
            return;
        }
        if (originalWasLeaf && uniformMaterial && topSample <= previousMinimum - 2 * resolution) {
            leaf(255, material);
            return;
        }
        // A formerly empty leaf can gain rock. Never merge a branch from
        // either published base, even if the new island covers it completely.
        if (originalWasLeaf && bottomSample >= previousMaximum + 2 * resolution &&
            topSample <= minimum - 2 * resolution && materialFor(minimum) === materialFor(maximum)) {
            leaf(255, materialFor(minimum));
            return;
        }
        if (level === 0) {
            const fractionalDensity = 0.5 + (minimum / resolution - y - 0.5) * 0.25;
            const density = Math.floor(clamp(fractionalDensity, 0, 1) * 255);
            const originalMaterial = originalWasSolidLeaf ? material : materialFor(originalMinimum);
            const surface = minimum > previousMinimum ? materialFor(minimum) : originalMaterial;
            leaf(density, density > 0 ? surface : 0);
            return;
        }

        byte(0);
        for (let child = 0; child < 8; child++) {
            checksum = Math.imul(checksum ^ child, 257);
            node(x * 2 + (child & 1), y + ((child & 2) === 0 ? 0 : size / 2),
                z * 2 + ((child >> 2) & 1), level - 1, originalWasSolidLeaf ? material : 0);
        }
    }

    node(easting, 0, northing, tileDepth);
    if (cursor + 4 > buffer.length) throw new Error('Terrain tile exceeded its buffer.');
    buffer.writeInt32LE(checksum, cursor);
    return gzipSync(buffer.subarray(0, cursor + 4), { level: 7 });
}

function checkTerrain() {
    for (let northing = 0; northing < 4; northing++) {
        for (let easting = 0; easting < 4; easting++) {
            const tile = terrainTileIndex(easting, northing);
            const bytes = gunzipSync(readFileSync(join(terrain, `Terrain${tile}.dat`)));
            if (bytes.readInt32LE(0) !== tileDepth) throw new Error(`Wrong depth for terrain tile ${tile}.`);
            let cursor = 4;
            let checksum = 0;

            function consume() {
                const value = bytes.readUInt8(cursor++);
                checksum = Math.imul(checksum ^ value, 257);
                return value;
            }

            function readNode(depth) {
                const flag = consume();
                if (flag === 1) {
                    const density = consume();
                    const material = consume();
                    if ((density === 0 && material !== 0) || (density !== 0 && ![shale, silt, shaleAndSilt].includes(material))) {
                        throw new Error(`Invalid material in terrain tile ${tile}.`);
                    }
                    return;
                }
                if (flag !== 0 || depth >= tileDepth) throw new Error(`Invalid node in terrain tile ${tile}.`);
                for (let child = 0; child < 8; child++) {
                    checksum = Math.imul(checksum ^ child, 257);
                    readNode(depth + 1);
                }
            }

            readNode(0);
            if (cursor + 4 !== bytes.length || checksum !== bytes.readInt32LE(cursor)) {
                throw new Error(`Terrain tile ${tile} failed its node checksum.`);
            }
        }
    }
}

const crcTable = Uint32Array.from({ length: 256 }, (_, initial) => {
    let bits = initial;
    for (let step = 0; step < 8; step++) bits = (bits >>> 1) ^ (bits & 1 ? 0xedb88320 : 0);
    return bits;
});

function pngChunk(type, data) {
    const buffer = Buffer.allocUnsafe(data.length + 12);
    buffer.writeUInt32BE(data.length);
    buffer.write(type, 4, 'ascii');
    data.copy(buffer, 8);
    let crc = 0xffffffff;
    for (let i = 4; i < 8 + data.length; i++) crc = crcTable[(crc ^ buffer[i]) & 255] ^ (crc >>> 8);
    buffer.writeUInt32BE((crc ^ 0xffffffff) >>> 0, 8 + data.length);
    return buffer;
}

function image(path, width, height, paint, filterRows = false) {
    const header = Buffer.alloc(13);
    header.writeUInt32BE(width);
    header.writeUInt32BE(height, 4);
    header[8] = 8;
    header[9] = 2;
    const stride = width * 3 + 1;
    const pixels = Buffer.allocUnsafe(height * stride);
    for (let j = 0; j < height; j++) {
        pixels[j * stride] = 0;
        for (let i = 0; i < width; i++) {
            const offset = j * stride + i * 3 + 1;
            const channels = paint(i, j, width, height);
            for (let c = 0; c < 3; c++) pixels[offset + c] = clamp(Math.round(channels[c]), 0, 255);
        }
    }
    if (filterRows) {
        // Filter upwards against the untouched previous row to preserve exact RGB while compressing smooth color fields.
        for (let j = height - 1; j > 0; j--) {
            const start = j * stride;
            pixels[start] = 2;
            for (let i = start + 1; i < start + stride; i++) pixels[i] -= pixels[i - stride];
        }
    }
    writeFileSync(path, Buffer.concat([
        Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]),
        pngChunk('IHDR', header),
        pngChunk('IDAT', deflateSync(pixels, { level: 7 })),
        pngChunk('IEND', Buffer.alloc(0))
    ]));
}

function grain(x, z) {
    const a = Math.PI * 2 * x;
    const b = Math.PI * 2 * z;
    return 0.47 * Math.sin(5 * a + 2 * b + 1.2 * Math.sin(6 * b))
        + 0.21 * Math.cos(13 * a - 21 * b)
        + 0.19 * Math.cos(8 * a + 11 * b)
        + 0.13 * Math.sin(35 * a + 24 * b);
}

function latticeNoise(x, z, cells, seed) {
    const a = x * cells;
    const b = z * cells;
    const i = Math.floor(a);
    const j = Math.floor(b);
    const u = ease(a - i);
    const v = ease(b - j);

    function sample(column, row) {
        const cx = ((column % cells) + cells) % cells;
        const cz = ((row % cells) + cells) % cells;
        const key = Math.imul(cx + 11, 0x1f123bb5) ^ Math.imul(cz + 23, 0x735a2d97) ^ seed;
        const hash = Math.imul(key ^ (key >>> 15), 0x45d9f3b);
        return ((hash ^ (hash >>> 16)) >>> 0) / 0xffffffff - 0.5;
    }

    const lower = sample(i, j) * (1 - u) + sample(i + 1, j) * u;
    const upper = sample(i, j + 1) * (1 - u) + sample(i + 1, j + 1) * u;
    return lower * (1 - v) + upper * v;
}

function surfacePixel(i, j, width, height) {
    return [(i / width - 0.5) * worldSize, (0.5 - j / height) * worldSize];
}

function normalPixel(dx, dz) {
    const length = Math.hypot(dx, dz, 1);
    return [127.5 * (1 - dx / length), 127.5 * (1 - dz / length), 127.5 * (1 + 1 / length)];
}

function blendColor(from, to, t) {
    return from.map((channel, index) => channel * (1 - t) + to[index] * t);
}

function paintTerrainMacro(i, j, width, height) {
    const [x, z] = surfacePixel(i, j, width, height);
    const aboveSea = elevation(x, z) - sea;
    const u = i / width;
    const v = j / height;
    const landforms = latticeNoise(u, v, 56, 317);
    const mottling = latticeNoise(u, v, 157, 983);
    const drift = latticeNoise(u, v, 361, 1633);
    const waterline = aboveSea + 0.38 * landforms + 0.18 * mottling;
    const deepSilt = blendColor([78, 82, 72], [100, 101, 82], landforms + 0.5);
    const shallowSand = blendColor(deepSilt, [145, 128, 99], ease((waterline + 5.8) / 5.4));
    const saturatedSand = blendColor(shallowSand, [165, 137, 101], ease((waterline + 0.9) / 1.55));
    const beach = blendColor(saturatedSand, [194, 164, 121], ease((waterline - 0.26) / 3.65));
    const warmEarth = blendColor([59, 43, 34], [95, 71, 54], landforms + 0.5);
    const soilCover = ease((aboveSea - 18 + 10 * landforms + 4 * mottling) / 14);
    const pattern = (8 * landforms + 9 * mottling + 12 * drift) * (1 + 0.65 * soilCover);
    // Lift and cool the seabed without coloring the water itself. No surface geometry is displaced.
    return blendColor(beach, warmEarth, soilCover).map(channel => channel + pattern);
}

function paintSediment({ albedo, normal, roughness, submerged }) {
    const size = 256;
    const height = new Float32Array(size * size);
    const tone = new Float32Array(height.length);
    const mineral = new Float32Array(height.length);
    for (let z = 0; z < size; z++) {
        for (let x = 0; x < size; x++) {
            const u = x / size;
            const v = z / size;
            const drifts = latticeNoise(u, v, 13, 419);
            const bend = 0.6 * latticeNoise(u, v, 7, 601) + 0.22 * latticeNoise(u, v, 23, 887);
            const phase = 2 * Math.PI * (3 * u + (submerged ? 11 : 17) * v + bend);
            const ripple = (0.5 + 0.5 * Math.sin(phase)) ** 2.2 - 0.36;
            const smallGrains = latticeNoise(u, v, 67, 1051);
            const fineGrains = latticeNoise(u, v, 137, 1321);
            const grains = 0.28 * smallGrains + 0.72 * fineGrains;
            const flecks = ease((latticeNoise(u, v, 189, 1429) - 0.23) / 0.25);
            const relief = (submerged ? 0.68 : 0.25) * ripple * (0.7 + 0.6 * drifts);
            const index = z * size + x;
            height[index] = 0.84 * grains + relief + 0.07 * flecks;
            tone[index] = 0.48 * smallGrains + 0.52 * fineGrains + relief + 0.15 * drifts;
            mineral[index] = flecks;
        }
    }

    image(join(textures, albedo), size, size, (i, j) => {
        const index = j * size + i;
        const value = (submerged ? 45 : 51) * tone[index];
        const fleck = mineral[index];
        const base = submerged ? [52, 49, 43] : [65, 55, 44];
        return [base[0] + value + 20 * fleck, base[1] + value + 16 * fleck, base[2] + value + 12 * fleck];
    });
    image(join(textures, normal), size, size, (i, j) => {
        const sample = (x, z) => height[((z + size) % size) * size + (x + size) % size];
        const gain = submerged ? 1.1 : 0.95;
        const dx = gain * (sample(i + 1, j) - sample(i - 1, j));
        const dz = gain * (sample(i, j + 1) - sample(i, j - 1));
        return normalPixel(dx, dz);
    });
    image(join(textures, roughness), size, size, (i, j) => {
        const index = j * size + i;
        const value = (submerged ? 136 : 160) + 43 * tone[index] + 23 * mineral[index];
        return [value, value, value];
    });
}

function paintTerrainTextures() {
    paintMinimap();
    // Spatial color preserves the two existing baked material groups in saves and on multiplayer clients.
    image(join(textures, 'ShelfMacro.png'), 2048, 2048, paintTerrainMacro, true);
    image(join(textures, 'ShelfNormal.png'), 512, 512, (i, j, width, height) => {
        const [x, z] = surfacePixel(i, j, width, height);
        const dx = (elevation(x + 4, z) - elevation(x - 4, z)) / 8;
        const dz = (elevation(x, z + 4) - elevation(x, z - 4)) / 8;
        return normalPixel(dx, dz);
    });
    paintSediment({ albedo: 'Shale.png', normal: 'GrainNormal.png', roughness: 'GrainRoughness.png', submerged: false });
    paintSediment({ albedo: 'Silt.png', normal: 'SiltNormal.png', roughness: 'SiltRoughness.png', submerged: true });
    image(join(textures, 'GrainHeight.png'), 256, 256, (i, j, width, height) => {
        const value = 124 + grain(i / width, j / height) * 104;
        return [value, value, value];
    });
}

function paintOrbitalTexture() {
    image(join(textures, 'OrbitalOcean.png'), 1536, 768, paintOrbitalOcean);
}

function paintPreview(i, j, width, height) {
    const x = i / width;
    const y = j / height;
    const horizon = 0.65;
    const grainValue = grain(x, y);
    const mist = Math.exp(-14 * Math.abs(y - horizon));
    let lightness = 21 + 56 * mist + 5 * grainValue + 22 * (1 - y);
    let color = [0.82 * lightness, 0.96 * lightness, 1.03 * lightness];
    if (y >= horizon) {
        lightness = 41 + 27 * mist + 16 * Math.sin(350 * (y - horizon) + 22 * x + 3 * grainValue) * (y - horizon);
        color = [0.55 * lightness, 0.82 * lightness, 0.93 * lightness];
    }

    const blackX = (x - 0.64) * width / height;
    const blackY = y - 0.24 + 0.16 * blackX;
    const radius = Math.hypot(blackX, blackY);
    const rim = Math.exp(-Math.pow((radius - 0.074) / 0.011, 2));
    const disk = Math.exp(-Math.pow(blackY / 0.019, 2) - Math.pow(blackX / 0.22, 2));
    if (radius < 0.064) color = [4, 7, 12];
    else {
        color[0] += rim * 177 + disk * 167;
        color[1] += rim * 114 + disk * 88;
        color[2] += rim * 49 + disk * 33;
    }

    const crest = 0.43 + 0.32 * Math.pow(x, 1.7) + 0.014 * Math.sin(25 * x) + 0.009 * grainValue;
    if (y > crest && y < horizon + 0.05) {
        const foam = Math.exp(-28 * (y - crest));
        const fall = Math.sin(35 * x + 18 * y + 2 * grainValue) * 0.5 + 0.5;
        color = [27 + 51 * foam + 8 * fall, 54 + 56 * foam + 12 * fall, 68 + 53 * foam + 16 * fall];
    }
    return color;
}

function paintDeepRegions() {
    image(join(textures, 'DeepRegions.png'), 256, 256, (i, j, width, height) => {
        const [x, z] = surfacePixel(i, j, width, height);
        // The outer shoal has a dry ridge suitable for a dedicated cobalt mine.
        const u = (x - 670 + 32 * Math.sin(z / 89)) / 420;
        const v = (z - 633 + 39 * Math.cos(x / 157)) / 260;
        if (u * u + v * v < 1) return [38, 109, 220];
        if (x < -280 + Math.sin(z / 330) * 135) return [43, 166, 125];
        if (x > 340 + Math.sin(z / 410) * 174) return [120, 102, 192];
        return [214, 93, 22];
    });
}

function paintMinimap() {
    image(join(textures, 'Minimap.png'), 512, 512, (i, j, width, height) => {
        const [x, z] = surfacePixel(i, j, width, height);
        const level = originalElevation(x, z) + islandLift(x, z);
        if (level < sea) return [29, 60 + (level - 13) * 10, 78 + (level - 13) * 10];
        const contours = (level % 7) * 1.5;
        const light = clamp(78 + 2.1 * (level - sea) - contours, 60, 178);
        return [light + 7, light + 4, light];
    });
}

function paintTextures() {
    paintTerrainTextures();
    paintDeepRegions();
    image(join(textures, 'PlayableBounds.png'), 256, 256, (i, j, width, height) => {
        const [x, z] = surfacePixel(i, j, width, height);
        const edge = Math.max(Math.abs(x), Math.abs(z));
        if (edge >= 1984) return [255, 0, 0];
        if (edge >= 1840) return [0, 0, 255];
        return [0, 255, 0];
    });
    image(join(textures, 'WorldPreview.png'), 640, 360, paintPreview);
    paintOrbitalTexture();
    image(join(mod, 'About/Preview.png'), 512, 288, paintPreview);
    image(join(mod, 'About/thumb.png'), 256, 144, paintPreview);
}

const verifyOnly = process.argv.includes('--verify');
const asteroidsOnly = process.argv.includes('--asteroids-only');
const texturesOnly = process.argv.includes('--textures-only');
const terrainTexturesOnly = process.argv.includes('--terrain-textures-only');
const orbitalTextureOnly = process.argv.includes('--orbital-texture-only');
const deepRegionsOnly = process.argv.includes('--deep-regions-only');
const focusedTextureBuild = terrainTexturesOnly || orbitalTextureOnly || deepRegionsOnly;
const surfaceOnly = process.argv.includes('--surface-only');
if (!verifyOnly && !texturesOnly && !focusedTextureBuild && !asteroidsOnly) {
    mkdirSync(terrain, { recursive: true });
    const levels = buildHeightBounds();
    const buffer = Buffer.allocUnsafe(36 * 1024 * 1024);
    for (let z = 0; z < 4; z++) {
        for (let x = 0; x < 4; x++) {
            const tile = terrainTileIndex(x, z);
            writeFileSync(join(terrain, `Terrain${tile}.dat`), encodeTile(levels, x, z, buffer));
        }
    }
}
if (!verifyOnly && !texturesOnly && !focusedTextureBuild && !surfaceOnly) buildAsteroidTerrain(terrain, asteroidLayout, asteroidProfiles);
if (!verifyOnly && !asteroidsOnly && !surfaceOnly) {
    mkdirSync(textures, { recursive: true });
    if (focusedTextureBuild) {
        if (terrainTexturesOnly) paintTerrainTextures();
        if (orbitalTextureOnly) paintOrbitalTexture();
        if (deepRegionsOnly) paintDeepRegions();
    } else {
        paintTextures();
    }
}

checkTerrain();
generateOrbitalIce(mod, buildField(), !verifyOnly && !texturesOnly && !focusedTextureBuild && !surfaceOnly);
const orbitalTiles = verifyAsteroidTerrain(terrain, asteroidLayout, asteroidProfiles);
const elevations = [elevation(0, 0), elevation(-1400, 40), elevation(446, -278), elevation(-588, 305)];
let lowestSpawn = elevations[0];
for (let z = -16; z <= 16; z++) {
    for (let x = -16; x <= 16; x++) {
        if (x * x + z * z <= 16 * 16) {
            lowestSpawn = Math.min(lowestSpawn, elevation(x, z));
        }
    }
}
if (lowestSpawn < sea + 2 || elevations[1] > sea || elevations[2] < sea + 45 || elevations[3] < sea + 30) {
    throw new Error('The landing shelf, seabed or high benches are out of their designed ranges.');
}
console.log(`Verified 16 surface tiles and ${orbitalTiles} asteroid tiles. Starter shelf ${elevations[0].toFixed(1)} m, waterline ${sea} m.`);
