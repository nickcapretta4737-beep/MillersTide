import { readFileSync, writeFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { furnishStation, makeUtilityRun } from './OrbitalStationFittings.mjs';

const file = fileURLToPath(new URL('../Mod/GameData/MillerTideOrbitalStation.xml', import.meta.url));
const deckHeight = 2001;
const compartmentHeight = 2003;
const stationCenter = { x: -49, z: 1 };
const chamberX = -21;
const innerDoorZ = 20;
const outerDoorZ = 24;
const habitat = [];
for (let z = 13; z <= 19; z += 2) {
    for (let x = -25; x <= -17; x += 2) habitat.push([x, z]);
}
const vestibule = [[chamberX, 21], [chamberX, 23]];
const deck = new Map();
const frames = new Map();
const devices = [];

const key = (x, z) => `${x},${z}`;
const position = (x, y, z) => `${x},${y},${z}`;
const addDeck = (x, z, color = 'Gray') => deck.set(key(x, z), { x, z, color });
const addFrame = (x, y, z, color, prefab = 'StructureFrameIron') =>
    frames.set(position(x, y, z), { prefab, x, y, z, color });
const addDevice = (prefab, x, y, z, options = {}) => devices.push({ prefab, x, y, z, ...options });

function distanceToSegment(x, z, start, finish) {
    const dx = finish.x - start.x;
    const dz = finish.z - start.z;
    const progress = Math.max(0, Math.min(1, ((x - start.x) * dx + (z - start.z) * dz) / (dx * dx + dz * dz)));
    return Math.hypot(x - start.x - progress * dx, z - start.z - progress * dz);
}

const modules = Array.from({ length: 12 }, (_, index) => {
    const angle = index * Math.PI / 6;
    const radialX = Math.cos(angle);
    const radialZ = Math.sin(angle);
    return {
        x: stationCenter.x + 2 * Math.round(16 * radialX),
        z: stationCenter.z + 2 * Math.round(16 * radialZ),
        radialX,
        radialZ,
    };
});

// Broad ring corridors link a dozen faceted modules around an open center.
for (let z = -37; z <= 39; z += 2) {
    for (let x = -87; x <= -11; x += 2) {
        if (modules.some((start, index) => distanceToSegment(x, z, start, modules[(index + 1) % modules.length]) <= 2.5))
            addDeck(x, z);
        if (modules.some(module =>
            Math.abs(x - module.x) <= 4 && Math.abs(z - module.z) <= 4 &&
            Math.abs(x - module.x) + Math.abs(z - module.z) < 8))
            addDeck(x, z, 'White');
        if ([modules[0], modules[4], modules[8]].some(module => distanceToSegment(x, z, stationCenter, module) <= 1.5))
            addDeck(x, z, 'Gray');
    }
}

// Keep the original deck and yellow walkway. Players can extend it into the open berth.
for (let dz = -3; dz <= 3; dz++) {
    for (let dx = -3; dx <= 3; dx++) {
        const absX = Math.abs(dx);
        const absZ = Math.abs(dz);
        if ((absX === 3 && absZ === 3) || (absX <= 1 && absZ <= 1)) continue;
        addDeck(-13 + 2 * dx, 1 + 2 * dz, absX === 3 || absZ === 3 ? 'Gray' : 'White');
    }
}
for (const z of [1, 3]) {
    for (const x of [-5, -3]) addDeck(x, z, 'Yellow');
}

for (const module of modules) {
    const x = module.x + 2 * Math.round(2 * module.radialX);
    const z = module.z + 2 * Math.round(2 * module.radialZ);
    if (x > -15) continue;
    addDeck(x, z, 'White');
    addFrame(x, compartmentHeight, z, 'Orange');
}

// Solid large-grid shells keep the roof and walking surface aligned with the native airlock faces.
const internalTiles = new Set([...habitat, ...vestibule].map(([x, z]) => key(x, z)));
const doorwayOutside = key(chamberX, 25);
for (const [x, z] of [...habitat, ...vestibule]) {
    addDeck(x, z, 'Gray');
    addFrame(x, compartmentHeight + 2, z, 'White');
    frames.delete(position(x, compartmentHeight, z));
    for (const [dx, dz] of [[2, 0], [-2, 0], [0, 2], [0, -2]]) {
        if (internalTiles.has(key(x + dx, z + dz)) || key(x + dx, z + dz) === doorwayOutside) continue;
        addDeck(x + dx, z + dz, 'Gray');
        addFrame(x + dx, compartmentHeight, z + dz, 'White');
    }
}
for (const z of [25, 27]) {
    for (const x of [-23, -21, -19]) addDeck(x, z, 'Yellow');
}
for (let z = 3; z <= 27; z += 2) {
    for (const x of [-13, -15]) {
        if (!deck.has(key(x, z))) addDeck(x, z);
    }
}
for (const x of [-21, -19, -17, -15, -13]) addDeck(x, 25, 'Yellow');

const closedDoor = { stage: 2, interactions: { OnOff: 1, Open: 0, Lock: 0, Mode: 0 } };
addDevice('StructureAirlock', chamberX, compartmentHeight, innerDoorZ, { ...closedDoor, name: 'Habitat airlock' });
addDevice('StructureAirlock', chamberX, compartmentHeight, outerDoorZ, { ...closedDoor, name: 'EVA airlock' });
addDevice('StructureRTG', -26, 2003.5, 15, { rotation: [0, 90, 180], name: 'Habitat Creative RTG' });
addDevice('StructurePassiveVent', -26, 2003.5, 18.5, { rotation: [0, 90, 180], name: 'Habitat recovery vent' });
addDevice('StructureActiveVent', -22, 2003.5, 22.5, { rotation: [0, 90, 180], name: 'Airlock gas recovery', interactions: { OnOff: 0, Mode: 0 } });
addDevice('StructureGasSensor', -20, 2003.5, 23, { rotation: [0, 270, 0], name: 'Airlock pressure' });
addDevice('StructureWallLight', -26, 2003.5, 17.5, { rotation: [0, 90, 0], interactions: { OnOff: 1 } });
addDevice('StructureWallLight', -20, 2003.5, 21.5, { rotation: [0, 270, 0], interactions: { OnOff: 1 } });
addDevice('StructureStorageLocker', -16, 2002, 15, { rotation: [0, 270, 0], name: 'EVA spares' });
addDevice('StructureStorageLocker', -16, 2002, 17.5, { rotation: [0, 270, 0], name: 'Ore staging locker' });
addDevice('StructureShelf', -16, 2003.5, 19, { rotation: [0, 270, 0] });
addDevice('StructureChairThickSingle', -23, 2002, 13, { name: 'EVA prep seat' });

// The original sealed room remains an auxiliary bay. Retain its devices and retrim its runs in place.
const cables = makeUtilityRun('cable');
cables.route([[-26, 2003, 15], [-26, 2002, 15], [-22.5, 2002, 15], [-22.5, 2002, 24.5]]);
for (const z of [20.5, 24.5]) cables.route([[-22.5, 2002, z], [-20.5, 2002, z]]);
cables.route([[-22.5, 2002, 22.5], [-22, 2002, 22.5], [-22, 2003, 22.5]]);
cables.route([[-22.5, 2002, 23], [-20, 2002, 23], [-20, 2003, 23]]);
cables.route([[-22.5, 2002, 17.5], [-26, 2002, 17.5], [-26, 2003, 17.5]]);
cables.route([[-22.5, 2002, 21.5], [-20, 2002, 21.5], [-20, 2003, 21.5]]);
for (const port of [[-26, 2003, 15], [-22, 2003, 22.5], [-20, 2003, 23], [-26, 2003, 17.5], [-20, 2003, 21.5]]) {
    cables.port(port, [0, 1, 0]);
}
for (const z of [20.5, 24.5]) {
    for (const x of [-21.5, -20.5]) cables.port([x, 2002, z], [0, 0, -1]);
}
const pipes = makeUtilityRun('pipe');
pipes.route([[-26, 2004, 18.5], [-22, 2004, 18.5], [-22, 2004, 22.5]]);
pipes.port([-26, 2004, 18.5], [0, -1, 0]);
pipes.port([-22, 2004, 22.5], [0, -1, 0]);
cables.emit(addDevice);
pipes.emit(addDevice);

for (const { x, z, color } of deck.values()) addFrame(x, deckHeight, z, color);

const steel = 'StructureFrame';
const rounded = 'StructureCompositeCladdingRounded';
const cladding = 'StructureCompositeCladdingPanel';
const cardinal = [[2, 0, 90], [-2, 0, 270], [0, 2, 0], [0, -2, 180]];
const ring = new Map();

// The ring has continuous machinery collars and deeper segmented pressure-vessel shapes.
for (let z = -41; z <= 43; z += 2) {
    for (let x = -91; x <= -13; x += 2) {
        if (x >= -29 && z >= 11 && z <= 27) continue;
        const inPod = modules.some(module => {
            const rx = x - module.x;
            const rz = z - module.z;
            const radial = rx * module.radialX + rz * module.radialZ;
            const tangent = rx * module.radialZ - rz * module.radialX;
            return Math.abs(radial) <= 5.75 && Math.abs(tangent) <= 5 && Math.abs(radial) + Math.abs(tangent) <= 9;
        });
        const inLink = modules.some((start, index) => distanceToSegment(x, z, start, modules[(index + 1) % modules.length]) <= 3.4);
        if (inPod || inLink) ring.set(key(x, z), { x, z, inPod });
    }
}
for (const { x, z, inPod } of ring.values()) {
    const missing = cardinal.filter(([dx, dz]) => !ring.has(key(x + dx, z + dz)));
    const shellColor = inPod ? 'White' : 'Gray';
    if (!frames.has(position(x, 2001, z))) addFrame(x, 2001, z, 'Gray', steel);
    if (inPod) addFrame(x, 1999, z, 'Gray', steel);
    if (missing.length === 0) {
        addFrame(x, 2007, z, shellColor, steel);
        continue;
    }
    const entry = z === 1 && x >= -25;
    if (!entry) {
        if (!frames.has(position(x, 2003, z))) addFrame(x, 2003, z, shellColor, steel);
        addFrame(x, 2005, z, shellColor, steel);
    }
    const faces = missing.filter(([dx, dz]) => {
        if (entry || (x + dx >= -29 && z + dz >= 11 && z + dz <= 27)) return false;
        return (x + 49) * dx + (z - 1) * dz > 0;
    });
    if (faces.length === 0) {
        addFrame(x, 2007, z, shellColor, steel);
        continue;
    }
    const [dx, dz, yaw] = faces[0];
    // The smooth side of this prefab faces local +Y and +Z. Yaw keeps it pointing up and out.
    addDevice(rounded, x, 2007, z, { color: shellColor, rotation: [0, yaw, 0] });
    if (!inPod) continue;
    addDevice(cladding, x + dx / 2, 2003, z + dz / 2, { color: 'Black', rotation: [0, yaw, 0] });
    addDevice(rounded, x, 1997, z, { color: shellColor, rotation: [90, yaw, 0] });
}

// Two 4 m high decks share a central access shaft. Engineered walls remain airtight behind the cladding.
const hub = { minX: -59, maxX: -39, minZ: -7, maxZ: 9, airHeights: [2003, 2005, 2009, 2011] };
for (let z = hub.minZ; z <= hub.maxZ; z += 2) {
    for (let x = hub.minX; x <= hub.maxX; x += 2) {
        if (!frames.has(position(x, 2001, z))) addFrame(x, 2001, z, 'Gray', steel);
        if (x !== -49 || z !== 1) addFrame(x, 2007, z, 'Gray', steel);
        addFrame(x, 2013, z, 'White', steel);
    }
}
for (const y of hub.airHeights) {
    for (let x = hub.minX; x <= hub.maxX; x += 2) {
        for (const [z, yaw] of [[hub.minZ - 2, 180], [hub.maxZ + 2, 0]]) {
            if (y === 2011 && (x === -55 || x === -53 || x === -45 || x === -43)) {
                addDevice('StructureWallPaddedWindowThin', x, y, z - (z < 1 ? -1 : 1), { color: 'White', stage: 2, rotation: [0, yaw, 0] });
            } else {
                addFrame(x, y, z, 'White', steel);
            }
        }
    }
    for (let z = hub.minZ; z <= hub.maxZ; z += 2) {
        addFrame(hub.minX - 2, y, z, 'White', steel);
        if (y !== 2003 || z !== 1) addFrame(hub.maxX + 2, y, z, 'White', steel);
    }
}
for (let x = -37; x <= -13; x += 2) {
    if (!frames.has(position(x, 2001, 1))) addFrame(x, 2001, 1, 'Yellow', steel);
    if (x > -35) continue;
    addFrame(x, 2005, 1, 'White', steel);
    for (const z of [-1, 3]) addFrame(x, 2003, z, 'White', steel);
}
for (let x = hub.minX; x <= hub.maxX; x += 2) {
    for (const [z, yaw] of [[-9, 180], [11, 0]]) {
        addDevice(rounded, x, 2013, z, { color: 'White', rotation: [0, yaw, 0] });
    }
}
for (const [x, yaw] of [[-61, 270], [-37, 90]]) {
    for (let z = hub.minZ; z <= hub.maxZ; z += 2) {
        addDevice(rounded, x, 2013, z, { color: 'White', rotation: [0, yaw, 0] });
    }
}
furnishStation({ addDevice });

function verifyRoom(start, capacity) {
    const seals = new Set(devices.filter(part => ['StructureAirlock', 'StructureWallPaddedWindowThin'].includes(part.prefab))
        .map(part => position(part.x, part.y, part.z)));
    const visited = new Set([position(...start)]);
    const queue = [start];
    const neighbors = [[2, 0, 0], [-2, 0, 0], [0, 2, 0], [0, -2, 0], [0, 0, 2], [0, 0, -2]];
    for (let i = 0; i < queue.length; i++) {
        const [x, y, z] = queue[i];
        for (const [dx, dy, dz] of neighbors) {
            const next = [x + dx, y + dy, z + dz];
            const cell = position(...next);
            if (visited.has(cell) || frames.has(cell) || seals.has(position(x + dx / 2, y + dy / 2, z + dz / 2))) continue;
            visited.add(cell);
            queue.push(next);
            if (queue.length > capacity) throw new Error(`Endurance room at ${start} is not sealed.`);
        }
    }
    if (queue.length !== capacity) throw new Error(`Endurance room at ${start} has ${queue.length} of ${capacity} planned cells.`);
}

const hubCapacity = 1 + ((hub.maxX - hub.minX) / 2 + 1) * ((hub.maxZ - hub.minZ) / 2 + 1) * hub.airHeights.length;
verifyRoom([-51, 2003, 1], hubCapacity);
verifyRoom([-37, 2003, 1], 2);
verifyRoom([-21, 2003, 17], habitat.length);
verifyRoom([-21, 2003, 21], vestibule.length);

const placements = new Set();
for (const { prefab, x, y, z } of [...frames.values(), ...devices]) {
    const placement = `${prefab}/${position(x, y, z)}`;
    if (prefab.startsWith('StructureLaunchMount') || x > -3)
        throw new Error(`Endurance must leave the orbital berth empty for player construction: ${placement}.`);
    if (placements.has(placement)) throw new Error(`Overlapping identical Endurance parts at ${placement}.`);
    placements.add(placement);
}

function structureXml({ prefab = 'StructureFrameIron', x, y, z, color, stage, rotation, name, interactions = {}, items = [] }) {
    const attributes = [`Id="${prefab}"`, 'HideInStartScreen="true"'].join(' ');
    const offset = `<Offset x="${x}" y="${y}" z="${z}" />`;
    const rotationXml = rotation ? `<Rotation x="${rotation[0]}" y="${rotation[1]}" z="${rotation[2]}" />` : '';
    return [
        `    <Structure ${attributes}>`,
        color && `      <Color Id="${color}" />`,
        name && `      <Name Value="${name}" />`,
        `      <SpawnPosition Rule="Explicit">${offset}${rotationXml}</SpawnPosition>`,
        stage !== undefined && `      <BuildState Index="${stage}" />`,
        ...Object.entries(interactions).map(([type, value]) => `      <Interaction Type="${type}" Value="${value}" />`),
        ...items.map(item => `      <Item Id="${item}" />`),
        '    </Structure>',
    ].filter(Boolean).join('\n');
}

const hull = [...frames.values()].sort((first, second) => first.y - second.y || first.z - second.z || first.x - second.x);
const xml = [
    '<?xml version="1.0" encoding="utf-8"?>',
    '<GameData>',
    '  <Spawn Id="MillerTideOrbitalStation" HideInStartScreen="true">',
    '    <!-- Generated by tools/OrbitalStation.mjs. The berth beyond the yellow walkway is open for player construction. -->',
    ...hull.map(part => structureXml({ ...part, stage: part.prefab === steel ? 3 : 2 })),
    ...devices.map(structureXml),
    '  </Spawn>',
    '</GameData>',
    '',
].join('\n');

if (process.argv.includes('--verify')) {
    if (readFileSync(file, 'utf8').replace(/\r\n/g, '\n') !== xml) throw new Error('Orbital station template is out of date.');
} else {
    writeFileSync(file, xml);
}

console.log(`Endurance: ${hull.length} frames, ${devices.length} fittings and devices, ${hubCapacity} central habitation cells, two sealed airlocks.`);
