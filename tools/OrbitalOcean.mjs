const fullTurn = 2 * Math.PI;
const radians = Math.PI / 180;

function smooth(low, high, value) {
    const t = Math.min(1, Math.max(0, (value - low) / (high - low)));
    return t * t * (3 - 2 * t);
}

function mix(start, end, weight) {
    return start + (end - start) * weight;
}

function hash(x, y, z) {
    let bits = Math.imul(x, 0x1aabb33) ^ Math.imul(y, 0x67c353) ^ Math.imul(z, 0x3fd76b) ^ 0x64f46d;
    bits = Math.imul(bits ^ (bits >>> 15), 0x2c1b3c6d);
    bits = Math.imul(bits ^ (bits >>> 12), 0x297a2d39);
    return ((bits ^ (bits >>> 15)) >>> 0) / 4294967295;
}

function noise(x, y, z) {
    const left = Math.floor(x);
    const bottom = Math.floor(y);
    const near = Math.floor(z);
    const u = smooth(0, 1, x - left);
    const v = smooth(0, 1, y - bottom);
    const w = smooth(0, 1, z - near);
    const front = mix(mix(hash(left, bottom, near), hash(left + 1, bottom, near), u),
        mix(hash(left, bottom + 1, near), hash(left + 1, bottom + 1, near), u), v);
    const back = mix(mix(hash(left, bottom, near + 1), hash(left + 1, bottom, near + 1), u),
        mix(hash(left, bottom + 1, near + 1), hash(left + 1, bottom + 1, near + 1), u), v);
    return mix(front, back, w);
}

function fractal(x, y, z, octaves) {
    let weight = 0.51;
    let sum = 0;
    for (let i = 0; i < octaves; i++) {
        sum += weight * noise(x, y, z);
        weight *= 0.49;
        x = 2.03 * x + 5.1;
        y = 2.03 * y - 6.7;
        z = 2.03 * z + 3.8;
    }
    return sum;
}

function islandChain(longitude, latitude, heading, length, width, bend, count, seed) {
    const lon = longitude * radians;
    const lat = latitude * radians;
    const angle = heading * radians;
    const horizontal = Math.cos(lat);
    const vertical = Math.sin(lat);
    const cos = Math.cos(lon);
    const sin = Math.sin(lon);
    const center = [horizontal * cos, vertical, horizontal * sin];
    const east = [-sin, 0, cos];
    const north = [-vertical * cos, horizontal, -vertical * sin];
    const along = east.map((value, index) => (value * Math.cos(angle) + north[index] * Math.sin(angle)) / length);
    const across = east.map((value, index) => (-value * Math.sin(angle) + north[index] * Math.cos(angle)) / width);
    const islands = Array.from({ length: count }, (_, index) => {
        const u = 1.75 * ((index + 0.5) / count - 0.5) + 0.16 * (hash(seed, index, 7) - 0.5);
        const v = 0.86 * (hash(seed, index, 17) - 0.5);
        const size = 0.53 + 0.76 * hash(seed, index, 37);
        return {
            u, v,
            radiusU: size * (0.11 + 0.16 * hash(seed, index, 41)),
            radiusV: size * (0.25 + 0.33 * hash(seed, index, 59)),
            latitudeKink: (hash(seed, index, 71) - 0.5) * 0.76,
            height: 0.37 + 0.66 * hash(seed, index, 89),
        };
    });
    return { center, along, across, bend, islands };
}

// Curved fracture belts give the shallow seas discontinuous reefs and mountains with a common direction.
const chains = [
    islandChain(29, 66, -18, 0.42, 0.14, 0.55, 8, 81),
    islandChain(133, 83, -22, 0.22, 0.092, 0.77, 6, 316),
    islandChain(154, 52, 52, 0.36, 0.14, -0.63, 7, 271),
    islandChain(245, 69, 25, 0.31, 0.10, 0.64, 6, 349),
    islandChain(327, 43, 31, 0.37, 0.11, -0.69, 6, 212),
    islandChain(80, 18, -36, 0.40, 0.11, 0.60, 8, 90),
    islandChain(188, 9, 33, 0.42, 0.15, -0.41, 9, 183),
    islandChain(274, 21, -24, 0.35, 0.11, 0.56, 7, 612),
    islandChain(21, -23, 10, 0.47, 0.14, 0.51, 9, 141),
    islandChain(121, -53, 31, 0.38, 0.13, -0.64, 7, 192),
    islandChain(230, -42, -45, 0.43, 0.15, 0.67, 8, 170),
    islandChain(318, -55, -6, 0.36, 0.12, -0.50, 6, 367),
];

function terrainHeight(x, y, z, folded, grain) {
    let elevation = -1;
    for (const { center, along, across, bend, islands } of chains) {
        if (x * center[0] + y * center[1] + z * center[2] < 0.81) continue;
        const u = x * along[0] + y * along[1] + z * along[2] + 0.17 * (folded - 0.50);
        const v = x * across[0] + y * across[1] + z * across[2] - bend * (u * u - 0.25) + 0.69 * (grain - 0.50);
        const shelf = 0.83 * (1 - smooth(0, 1.65, u * u + 0.38 * v * v));
        if (shelf <= 0) continue;
        let relief = 0;
        for (const island of islands) {
            const up = (u - island.u) / island.radiusU;
            const side = (v - island.v - island.latitudeKink * (u - island.u)) / island.radiusV;
            const distance = up * up + side * side;
            if (distance >= 1.45) continue;
            relief = Math.max(relief, island.height * (1 - smooth(0.02, 1.45, distance)));
        }
        elevation = Math.max(elevation, -1 + shelf + relief + (folded - 0.51) * 0.31 * shelf);
    }
    return elevation;
}

function cyclone(x, y, z, radius, twist) {
    const length = Math.hypot(x, y, z);
    const horizontal = Math.hypot(x, z);
    const center = [x / length, y / length, z / length];
    return {
        center,
        east: [-z / horizontal, 0, x / horizontal],
        north: [x / horizontal * center[1], -horizontal / length, z / horizontal * center[1]],
        radius,
        twist,
    };
}

const cyclones = [
    cyclone(-0.26, 0.94, -0.26, 0.38, 5.8),
    cyclone(0.75, 0.66, 0.38, 0.51, -4.2),
    cyclone(-0.78, 0.38, 0.64, 0.44, 4.9),
    cyclone(0.34, 0.60, -0.87, 0.52, -4.5),
    cyclone(0.81, -0.47, -0.18, 0.54, 5.4),
    cyclone(-0.52, -0.74, -0.36, 0.48, -4.5),
];

function cloudCoverage(x, y, z) {
    const wx = x + 0.29 * (fractal(2.8 * x - 3, 3.4 * y + 5, 2.8 * z, 4) - 0.5);
    const wy = y + 0.48 * (fractal(2.9 * x + 7, 3.2 * y - 8, 2.9 * z + 4, 4) - 0.5);
    const wz = z + 0.31 * (fractal(2.8 * x, 3.1 * y + 5, 2.8 * z + 9, 4) - 0.5);
    const fronts = fractal(5.2 * wx, 10.9 * wy, 5.2 * wz, 6);
    const streaks = fractal(22.3 * wx + 4, 50.1 * wy - 2, 22.3 * wz, 5);
    let storms = 0;
    for (const { center, east, north, radius, twist } of cyclones) {
        if (x * center[0] + y * center[1] + z * center[2] < 0.77) continue;
        const u = x * east[0] + z * east[2];
        const v = x * north[0] + y * north[1] + z * north[2];
        const distance = Math.hypot(u, v) / radius;
        if (distance > 1) continue;
        const spiral = 2 * Math.atan2(v, u) + twist * distance + streaks * 2;
        const arm = smooth(-0.75, 0.98, Math.cos(spiral));
        const shape = smooth(0.07, 0.21, distance) * (1 - smooth(0.52, 1, distance));
        storms += 0.37 * shape * arm;
    }
    const cover = fronts * 0.80 + streaks * 0.20 + storms;
    return { body: smooth(0.51, 0.775, cover), wisps: smooth(0.46, 0.67, cover) * smooth(0.35, 0.64, streaks) };
}

// Latitude sampled from the north down. Every field lives in 3D so the
// texture wraps and neither pole develops a longitude seam.
export function paintOrbitalOcean(column, row, width, height) {
    const longitude = fullTurn * (column + 0.5) / width;
    const latitude = Math.PI * (row + 0.5) / height;
    const horizontal = Math.sin(latitude);
    const x = horizontal * Math.cos(longitude);
    const y = Math.cos(latitude);
    const z = horizontal * Math.sin(longitude);
    const broadWater = fractal(3.4 * x + 5, 4.8 * y - 5, 3.4 * z + 2, 5);
    const folds = fractal(8.2 * x - 4, 11.5 * y + 1, 8.2 * z + 8, 5);
    const band = Math.sin((6.4 * y + 1.35 * x - 0.64 * z + 1.61 * broadWater + folds * 0.51) * Math.PI);
    const pressureFront = smooth(-0.28, 0.94, band) * smooth(0.34, 0.75, broadWater);
    const eddies = fractal(10.8 * x + 6.1 * folds, 23.1 * y + 3.3 * broadWater, 10.8 * z - 5.1 * folds, 5);
    const current = 0.30 * pressureFront + 0.70 * smooth(0.34, 0.74, eddies);
    const grain = fractal(53 * x - 31, 53 * y + 19, 53 * z - 17, 4);
    const heightAboveWater = terrainHeight(x, y, z, folds, grain);
    const continentalRise = smooth(-0.78, -0.17, heightAboveWater);
    const shoals = smooth(-0.33, -0.065, heightAboveWater) * (0.63 + 0.36 * grain);
    const beach = smooth(-0.009, 0.019, heightAboveWater);
    const upland = smooth(0.026, 0.24, heightAboveWater);
    const ridge = smooth(0.22, 0.67, heightAboveWater) * smooth(0.34, 0.72, folds);

    const sea = [13 + 19 * broadWater + 23 * current, 36 + 43 * broadWater + 44 * current,
        70 + 57 * broadWater + 52 * current];
    const shelf = [24 + 17 * eddies, 76 + 34 * eddies, 111 + 34 * eddies];
    const reef = [42 + 27 * grain, 122 + 51 * grain, 134 + 36 * grain];
    const sand = [159 + 44 * grain, 128 + 44 * grain, 94 + 46 * grain];
    const rock = [61 + 54 * grain + 65 * ridge, 58 + 52 * grain + 45 * ridge, 54 + 50 * grain + 37 * ridge];

    const { body, wisps } = cloudCoverage(x, y, z);
    const cloud = Math.min(1, body * 0.91 + 0.25 * wisps);
    const billows = fractal(43 * x + folds * 5, 43 * y - 7, 43 * z + broadWater * 5, 3);
    const cloudTone = 0.57 * body + 0.32 * billows + 0.11 * grain;
    const cloudColor = [166 + 101 * cloudTone, 184 + 85 * cloudTone, 202 + 66 * cloudTone];
    const cloudShade = 0.10 * wisps + 0.11 * body * (1 - billows);
    return sea.map((channel, index) => {
        const water = mix(mix(channel, shelf[index], continentalRise * 0.83), reef[index], shoals);
        const surface = mix(water, mix(sand[index], rock[index], upland), beach);
        return mix(surface * (1 - cloudShade), cloudColor[index], cloud);
    });
}
