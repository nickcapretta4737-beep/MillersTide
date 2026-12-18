import { writeFileSync } from 'node:fs';
import { pathToFileURL } from 'node:url';
import { crc32, deflateSync } from 'node:zlib';

export const width = 3072;
export const height = 2304;
const tilt = -9 * Math.PI / 180;
const cosTilt = Math.cos(tilt);
const sinTilt = Math.sin(tilt);

const glowColor = [0.70, 0.28, 0.145];
const orange = [0.96, 0.47, 0.23];
const gold = [1, 0.71, 0.40];
const hotWhite = [1, 0.94, 0.79];
const shadow = [0.006, 0.009, 0.016];
const diskColor = [0, 0, 0];

function smooth(from, to, value) {
    const t = Math.min(1, Math.max(0, (value - from) / (to - from)));
    return t * t * (3 - 2 * t);
}

function gaussian(distance, width) {
    const normalized = distance / width;
    return Math.exp(-normalized * normalized);
}

function mix(a, b, amount) {
    return a + (b - a) * amount;
}

function hash(x, y) {
    const bits = Math.imul(x, 0x1f123bb5) ^ Math.imul(y, 0x05491333);
    const mixed = Math.imul(bits ^ (bits >>> 16), 0x45d9f3b);
    return ((mixed ^ (mixed >>> 16)) >>> 0) / 4294967295;
}

function noise(x, y) {
    const x0 = Math.floor(x);
    const y0 = Math.floor(y);
    const horizontal = smooth(0, 1, x - x0);
    const vertical = smooth(0, 1, y - y0);
    const near = mix(hash(x0, y0), hash(x0 + 1, y0), horizontal);
    const far = mix(hash(x0, y0 + 1), hash(x0 + 1, y0 + 1), horizontal);
    return mix(near, far, vertical);
}

function over(pixel, color, opacity) {
    if (opacity < 0.0003) return;
    const alpha = Math.min(1, opacity);
    const remaining = 1 - alpha;
    pixel[0] = color[0] * alpha + pixel[0] * remaining;
    pixel[1] = color[1] * alpha + pixel[1] * remaining;
    pixel[2] = color[2] * alpha + pixel[2] * remaining;
    pixel[3] = alpha + pixel[3] * remaining;
}

export function paintGargantua(u, v, pixel) {
    pixel.fill(0);
    const x = u * cosTilt + v * sinTilt;
    const y = -u * sinTilt + v * cosTilt;
    const radius = Math.sqrt(x * x + y * y);
    const sides = mix(1, 0.50, smooth(-1.6, 1.6, x));
    const lens = Math.sqrt((x / 1.3) ** 2 + ((y - 0.035) / 1.07) ** 2);
    const upperArc = mix(0.32, 1, smooth(-0.35, 0.46, y)) * sides;

    if (lens > 0.75 && lens < 1.48) {
        const azimuth = Math.atan2(y, x);
        const warp = 0.010 * Math.sin(azimuth * 12 + 0.9) + 0.006 * Math.sin(azimuth * 27 - 0.6);
        const flow = noise(x * 31 + 11, y * 26 - 8);
        const light = mix(0.62, 1, flow);
        const first = lens - 1.016 + warp;
        const second = lens - 1.086 + 0.52 * warp;
        const third = lens - 1.159 - 0.65 * warp;
        over(pixel, glowColor, gaussian(lens - 1.08, 0.15) * upperArc * 0.30);
        over(pixel, orange, gaussian(first, 0.030) * upperArc * 0.41);
        over(pixel, gold, gaussian(first, 0.014) * upperArc * light * 0.76);
        over(pixel, hotWhite, gaussian(first + 0.003, 0.005) * upperArc * flow * 0.53);
        over(pixel, orange, gaussian(second, 0.016) * upperArc * light * 0.42);
        over(pixel, orange, gaussian(third, 0.014) * upperArc * light * 0.28);
        over(pixel, gold, gaussian(third - 0.019, 0.008) * upperArc * light * 0.16);
    }

    over(pixel, gold, gaussian(radius - 0.803, 0.014) * sides * 0.56);
    over(pixel, hotWhite, gaussian(radius - 0.801, 0.008) * sides * 0.85);
    over(pixel, shadow, 1 - smooth(0.779, 0.790, radius));

    const bend = 0.23 * gaussian(x, 1.13);
    const lifted = y + bend;
    const diskRadius = Math.sqrt(x * x + (lifted / 0.225) ** 2);
    const diskShape = smooth(0.73, 0.95, diskRadius) * (1 - smooth(1.28, 2.42, diskRadius));
    const nearSide = Math.max(1 - smooth(-0.06, 0.04, y), smooth(0.75, 0.90, radius));
    const disk = diskShape * nearSide * sides;
    if (disk > 0.001) {
        // Elongate turbulence along the flow and carry the bands around its projected curvature.
        const drift = noise(x * 4 + 3, diskRadius * 7 - 2);
        const flow = noise(x * 12 + 8, diskRadius * 23 - 6);
        const smallFlow = noise(x * 38 - 11, diskRadius * 71 + 5);
        const shear = 0.11 * Math.sin(3.2 * x) * smooth(0.74, 2.42, diskRadius);
        const phase = (diskRadius + shear) * 67 + 4.3 * drift + 3.6 * flow + Math.sin(x * 3.6);
        const dense = 0.52 + 0.17 * Math.sin(phase) + 0.10 * Math.sin(2.29 * phase + 4 * smallFlow) + 0.25 * flow;
        const heat = 1 - smooth(0.94, 2.05, diskRadius);
        for (let channel = 0; channel < 3; channel++)
            diskColor[channel] = mix(glowColor[channel], hotWhite[channel], 0.28 + heat * 0.72);
        over(pixel, diskColor, disk * dense);
        over(pixel, hotWhite, disk * heat * smallFlow * Math.max(0, Math.sin(phase + 0.4)) * 0.29);
    }

    const centerLine = lifted + 0.010 * Math.sin(x * 6);
    const tail = (1 - smooth(0.76, 2.42, Math.abs(x))) * nearSide * sides;
    over(pixel, gold, gaussian(centerLine, 0.040) * tail * 0.42);
    over(pixel, hotWhite, gaussian(centerLine, 0.016) * tail * 0.79);
}

function chunk(type, data) {
    const name = Buffer.from(type);
    const result = Buffer.alloc(data.length + 12);
    result.writeUInt32BE(data.length);
    name.copy(result, 4);
    data.copy(result, 8);
    result.writeUInt32BE(crc32(result.subarray(4, 8 + data.length)), 8 + data.length);
    return result;
}

export function createPng(imageWidth, imageHeight, sample) {
    const stride = 1 + 4 * imageWidth;
    const filtered = Buffer.alloc(stride * imageHeight);
    const pixel = new Float64Array(4);
    const previous = new Uint8Array(4);
    for (let row = 0; row < imageHeight; row++) {
        const line = row * stride;
        filtered[line] = 1;
        previous.fill(0);
        for (let column = 0; column < imageWidth; column++) {
            sample(column, row, pixel);
            const alpha = Math.round(pixel[3] * 255);
            const offset = line + 1 + 4 * column;
            for (let channel = 0; channel < 4; channel++) {
                const byte = channel === 3 ? alpha : alpha === 0 ? 0 : Math.round(255 * pixel[channel] / pixel[3]);
                filtered[offset + channel] = (byte - previous[channel]) & 255;
                previous[channel] = byte;
            }
        }
    }

    const header = Buffer.alloc(13);
    header.writeUInt32BE(imageWidth);
    header.writeUInt32BE(imageHeight, 4);
    header[8] = 8;
    header[9] = 6;
    return Buffer.concat([
        Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]),
        chunk('IHDR', header), chunk('IDAT', deflateSync(filtered)), chunk('IEND', Buffer.alloc(0))
    ]);
}

if (process.argv[1] && pathToFileURL(process.argv[1]).href === import.meta.url) {
    const png = createPng(width, height, (column, row, pixel) => {
        const u = (2 * (column + 0.5) / width - 1) * 2.6;
        const v = (1 - 2 * (row + 0.5) / height) * 2.6 * height / width;
        paintGargantua(u, v, pixel);
    });
    const destination = new URL('../Mod/GameData/Worlds/MillerTide/Textures/Gargantua.png', import.meta.url);
    writeFileSync(process.argv[2] ?? destination, png);
    console.log(`Gargantua: ${width} × ${height}, ${png.length} bytes`);
}
