import { readFileSync, writeFileSync } from 'node:fs';
import { createPng } from './GargantuaTexture.mjs';

const textureSize = 1024;
const cirrusSize = 768;
const volumeSize = 384;
const layers = 32;
const area = volumeSize * volumeSize;
const destination = new URL('../Mod/GameData/Worlds/MillerTide/Textures/SkyClouds.png', import.meta.url);
const cirrusDestination = new URL('../Mod/GameData/Worlds/MillerTide/Textures/SkyCirrus.png', import.meta.url);

const mix = (a, b, t) => a + (b - a) * t;
const saturate = x => Math.min(1, Math.max(0, x));
const smooth = x => x * x * (3 - 2 * x);
const wrap = (x, size) => (x % size + size) % size;

function lattice(width, depth, height, seed) {
    const values = Float32Array.from({ length: width * depth * height }, () => {
        seed ^= seed << 13;
        seed ^= seed >>> 17;
        seed ^= seed << 5;
        return (seed >>> 0) / 0x100000000;
    });

    return (u, v, w = 0) => {
        const x = u * width, z = v * depth, y = w * height;
        const xi = Math.floor(x), zi = Math.floor(z), yi = Math.floor(y);
        const tx = smooth(x - xi), tz = smooth(z - zi), ty = smooth(y - yi);
        const x0 = wrap(xi, width), x1 = (x0 + 1) % width;
        const z0 = wrap(zi, depth) * width, z1 = (wrap(zi, depth) + 1) % depth * width;
        const y0 = wrap(yi, height) * width * depth;
        const y1 = (wrap(yi, height) + 1) % height * width * depth;
        const slice = offset => mix(mix(values[offset + z0 + x0], values[offset + z0 + x1], tx),
            mix(values[offset + z1 + x0], values[offset + z1 + x1], tx), tz);
        return mix(slice(y0), slice(y1), ty);
    };
}

function buildVolume() {
    const weather = lattice(7, 5, 1, 0x3596d7ab);
    const groups = lattice(11, 9, 1, 0x97169b95);
    const warpX = lattice(4, 5, 1, 0x26a2e51b);
    const warpZ = lattice(5, 4, 1, 0x8599755d);
    const lobes = lattice(15, 13, 6, 0x868e9573);
    const billows = lattice(31, 27, 11, 0x479af91d);
    const folds = lattice(63, 59, 19, 0xd61299e1);
    const wisps = lattice(117, 103, 21, 0x662cdab1);
    const volume = new Float32Array(layers * area);

    for (let z = 0; z < volumeSize; z++) {
        for (let x = 0; x < volumeSize; x++) {
            const u = (x + 0.5) / volumeSize;
            const v = (z + 0.5) / volumeSize;
            const sx = u + 0.15 * (warpX(u, v) - 0.5);
            const sz = v + 0.13 * (warpZ(u, v) - 0.5);
            const cover = 0.72 * weather(sx, sz) + 0.28 * groups(sx, sz);
            const horizontalDensity = 1.7 * (cover - 0.49);
            if (horizontalDensity < -0.45) continue;

            const top = 0.29 + 0.43 * smooth(saturate((cover - 0.39) / 0.37));
            const underside = 0.10 + 0.12 * groups(sx + 0.37, sz + 0.28) + 0.10 * lobes(sx, sz, 0.18);
            const thickness = top - underside;
            for (let y = 0; y < layers; y++) {
                const w = (y + 0.5) / layers;
                const shaped = Math.abs((2 * (w - underside) / thickness) - 1);
                const edge = 0.15 * shaped * shaped;
                if (edge > horizontalDensity + 0.45) continue;

                // The smallest features feather the silhouettes while larger volumes make self-shadowed lobes.
                const texture = 0.50 * (lobes(sx, sz, w) - 0.5) +
                    0.232 * (billows(sx, sz, w) - 0.5) + 0.113 * (folds(sx, sz, w) - 0.5) +
                    0.044 * (wisps(sx, sz, w) - 0.5);
                const density = saturate(1.65 * (horizontalDensity + texture - edge));
                volume[y * area + z * volumeSize + x] = density;
            }
        }
    }

    return volume;
}

function projectClouds(volume) {
    const light = new Float32Array(volume.length);
    let above = new Float32Array(area);
    let shadow = new Float32Array(area);

    // Integrate the optical path toward an oblique light. Both sampling axes wrap around the tile.
    for (let y = layers - 1; y >= 0; y--) {
        const layer = y * area;
        for (let z = 0; z < volumeSize; z++) {
            const row = z * volumeSize;
            const sunRow = wrap(z - 1, volumeSize) * volumeSize;
            for (let x = 0; x < volumeSize; x++) {
                const sunColumn = (x + 1) % volumeSize;
                const index = layer + row + x;
                const opticalDepth = mix(mix(above[row + x], above[row + sunColumn], 0.68),
                    mix(above[sunRow + x], above[sunRow + sunColumn], 0.38), 0.43);
                light[index] = 0.55 + 0.44 * Math.exp(-0.30 * opticalDepth);
                shadow[row + x] = opticalDepth + 0.52 * volume[index];
            }
        }
        [above, shadow] = [shadow, above];
    }

    const opacity = new Float32Array(area);
    const luminance = new Float32Array(area);
    const underside = new Float32Array(area);
    for (let i = 0; i < area; i++) {
        let transmission = 1;
        let scatteredLight = 0;
        let scatterHeight = 0;
        for (let y = 0; y < layers; y++) {
            const index = y * area + i;
            const extinction = 1 - Math.exp(-0.48 * volume[index]);
            const scatterWeight = extinction * transmission;
            scatteredLight += scatterWeight * light[index];
            scatterHeight += scatterWeight * (y + 0.5) / layers;
            transmission *= 1 - extinction;
        }
        opacity[i] = 1 - transmission;
        luminance[i] = scatteredLight;
        underside[i] = opacity[i] > 0.01 ? scatterHeight / opacity[i] : 0.35;
    }
    return { opacity, luminance, underside };
}

function sampleGrid(values, x, y) {
    const left = Math.floor(x), top = Math.floor(y);
    const x0 = wrap(left, volumeSize), x1 = (x0 + 1) % volumeSize;
    const y0 = wrap(top, volumeSize) * volumeSize;
    const y1 = (wrap(top, volumeSize) + 1) % volumeSize * volumeSize;
    return mix(mix(values[y0 + x0], values[y0 + x1], x - left),
        mix(values[y1 + x0], values[y1 + x1], x - left), y - top);
}

const projected = projectClouds(buildVolume());
function paintCloud(u, v, pixel) {
    const x = u * volumeSize - 0.5;
    const y = v * volumeSize - 0.5;
    // The PNG writer converts these premultiplied channels to straight RGB.
    const opacity = sampleGrid(projected.opacity, x, y);
    const rim = sampleGrid(projected.underside, x + 1.9, y - 1.2) -
        sampleGrid(projected.underside, x - 1.9, y + 1.2);
    const contrast = 0.19 * Math.tanh(rim * 15) * smooth(opacity);
    const light = Math.min(opacity, Math.max(0, sampleGrid(projected.luminance, x, y) + opacity * contrast));
    const edge = smooth(1 - opacity);
    pixel[0] = Math.min(opacity, light * mix(0.94, 1.02, edge));
    pixel[1] = light * mix(0.97, 1.00, edge);
    pixel[2] = light * mix(1.00, 0.97, edge);
    pixel[3] = opacity;
}

const cirrusBanks = lattice(5, 8, 1, 0x8471457b);
const cirrusFlow = lattice(5, 5, 1, 0xf4293fb1);
const cirrusRidges = lattice(13, 47, 1, 0x97a4b76d);
const cirrusThreads = lattice(35, 123, 1, 0x1955b76b);
const cirrusHaze = lattice(61, 159, 1, 0xf39d73d1);

function paintCirrus(u, v, pixel) {
    const bank = cirrusBanks(u, v);
    const flow = cirrusFlow(u, v);
    const windward = u + 0.065 * (bank - 0.5);
    const trailing = v + 0.20 * (flow - 0.5) + u;
    const ridge = cirrusRidges(windward, trailing);
    const filament = cirrusThreads(windward + 0.16, trailing + 0.32);
    const haze = cirrusHaze(windward, trailing);
    const mask = smooth(saturate((bank - 0.30) / 0.44));
    const sheet = smooth(saturate((0.73 * ridge + 0.27 * filament - 0.43) / 0.39));
    const strands = smooth(saturate((filament - 0.57) / 0.34));
    const alpha = mask * (0.46 * sheet + 0.14 * strands * haze);
    const light = alpha * (0.66 + 0.31 * ridge);
    pixel[0] = light * 0.94;
    pixel[1] = light * 0.98;
    pixel[2] = light;
    pixel[3] = alpha;
}

let clearPixels = 0, opaquePixels = 0, alphaSum = 0;
const texture = createPng(textureSize, textureSize, (x, y, pixel) => {
    paintCloud((x + 0.5) / textureSize, (y + 0.5) / textureSize, pixel);
    if (pixel[3] < 0.02) clearPixels++;
    if (pixel[3] > 0.8) opaquePixels++;
    alphaSum += pixel[3];
});
const cirrus = createPng(cirrusSize, cirrusSize, (x, y, pixel) =>
    paintCirrus((x + 0.5) / cirrusSize, (y + 0.5) / cirrusSize, pixel));

if (process.argv.includes('--verify')) {
    if (!texture.equals(readFileSync(destination))) throw new Error('Generated sky cloud texture is out of date.');
    if (!cirrus.equals(readFileSync(cirrusDestination))) throw new Error('Generated cirrus texture is out of date.');
} else {
    writeFileSync(destination, texture);
    writeFileSync(cirrusDestination, cirrus);
}

const previewIndex = process.argv.indexOf('--preview');
if (previewIndex >= 0 && process.argv[previewIndex + 1]) {
    const previewSize = 640;
    const sky = [0.27, 0.49, 0.70];
    const high = [0, 0, 0, 0];
    const preview = createPng(previewSize, previewSize, (x, y, pixel) => {
        paintCloud(1.4 * x / previewSize, 1.4 * y / previewSize, pixel);
        paintCirrus(1.26 * y / previewSize + 0.19, -1.26 * x / previewSize + 0.34, high);
        const underlay = 1 - pixel[3];
        for (let channel = 0; channel < 3; channel++)
            pixel[channel] += (high[channel] + sky[channel] * (1 - high[3])) * underlay;
        pixel[3] = 1;
    });
    writeFileSync(process.argv[previewIndex + 1], preview);
}

function percentage(total) {
    return (100 * total / (textureSize * textureSize)).toFixed(1) + '%';
}

console.log(`Sky clouds: ${textureSize} × ${textureSize}, ${texture.length} bytes. Cirrus: ${cirrusSize} × ${cirrusSize}, ${cirrus.length} bytes.`);
console.log(`${percentage(clearPixels)} clear, ${percentage(opaquePixels)} dense, ${percentage(alphaSum)} mean opacity.`);
