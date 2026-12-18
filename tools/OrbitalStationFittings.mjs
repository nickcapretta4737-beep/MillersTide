const east = [1, 0, 0];
const west = [-1, 0, 0];
const up = [0, 1, 0];
const down = [0, -1, 0];
const north = [0, 0, 1];
const south = [0, 0, -1];
const axes = [east, west, up, down, north, south];

// The port axes are the native prefab connection transforms, in local space.
const fittingShapes = {
    cable: {
        StructureCableStraight: [north, south],
        StructureCableCorner: [west, north],
        StructureCableJunction: [north, south, west],
        StructureCableCorner3: [west, north, down],
        StructureCableJunction4: [north, south, east, west],
        StructureCableCorner4: [north, south, west, down],
        StructureCableJunction5: [north, south, east, west, up],
        StructureCableJunction6: axes,
    },
    pipe: {
        StructurePipeStraight: [north, south],
        StructurePipeCorner: [west, south],
        StructurePipeTJunction: [north, south, west],
        StructurePipeCrossJunction3: [west, south, up],
        StructurePipeCrossJunction: [north, south, east, west],
        StructurePipeCrossJunction4: [west, north, up, down],
        StructurePipeCrossJunction5: [east, west, north, up, down],
        StructurePipeCrossJunction6: axes,
    },
};

function rotate90(point, turns, step) {
    for (let i = 0; i < turns; i++) point = step(point);
    return point;
}

function transform(point, x, y, z) {
    // Quaternion.Euler applies local Z, X, then Y rotations.
    const roll = rotate90(point, z, ([a, b, c]) => [-b, a, c]);
    const pitch = rotate90(roll, x, ([a, b, c]) => [a, -c, b]);
    return rotate90(pitch, y, ([a, b, c]) => [c, b, -a]);
}

const directionKey = dirs => dirs.map(dir => dir.join(',')).sort().join('/');

function buildOrientations(shapes) {
    const options = new Map();
    for (const [prefab, ports] of Object.entries(shapes)) {
        for (let x = 0; x < 4; x++) {
            for (let y = 0; y < 4; y++) {
                for (let z = 0; z < 4; z++) {
                    const key = directionKey(ports.map(dir => transform(dir, x, y, z)));
                    if (!options.has(key)) options.set(key, { prefab, rotation: [90 * x, 90 * y, 90 * z] });
                }
            }
        }
    }
    return options;
}

const orientations = Object.fromEntries(Object.entries(fittingShapes).map(([kind, shapes]) => [kind, buildOrientations(shapes)]));

function halfGrid(point) {
    if (point.length !== 3 || !point.every(v => Number.isInteger(2 * v)))
        throw new Error(`Utility coordinate ${point.join(',')} is outside the half-meter grid.`);
    return point.map(v => 2 * v);
}

export function makeUtilityRun(kind) {
    if (!orientations[kind]) throw new Error(`Unknown utility ${kind}.`);
    const pieces = new Map();
    const terminals = [];

    function pieceAt(point) {
        const key = point.join(',');
        if (!pieces.has(key)) pieces.set(key, { point, ports: new Map(), neighbors: new Set() });
        return pieces.get(key);
    }

    function connect(from, to, dir) {
        const start = pieceAt(from);
        const end = pieceAt(to);
        const other = dir.map(v => -v);
        start.ports.set(dir.join(','), dir);
        start.neighbors.add(end);
        end.ports.set(other.join(','), other);
        end.neighbors.add(start);
    }

    function route(points) {
        for (let i = 1; i < points.length; i++) {
            const start = halfGrid(points[i - 1]);
            const finish = halfGrid(points[i]);
            const delta = finish.map((v, axis) => v - start[axis]);
            if (delta.filter(Boolean).length !== 1)
                throw new Error(`Utility segment must follow one axis: ${start.join(',')} to ${finish.join(',')}.`);
            const dir = delta.map(Math.sign);
            for (let step = 0; step < Math.max(...delta.map(Math.abs)); step++) {
                const from = start.map((v, axis) => v + step * dir[axis]);
                const to = from.map((v, axis) => v + dir[axis]);
                connect(from, to, dir);
            }
        }
    }

    function port(point, dir) {
        if (!axes.some(axis => axis.every((v, index) => v === dir[index])))
            throw new Error(`Utility terminal at ${point.join(',')} needs a native cardinal port direction.`);
        terminals.push({ point: halfGrid(point), dir });
    }

    function emit(addDevice) {
        if (!pieces.size) throw new Error(`Empty ${kind} network.`);
        for (const { point, dir } of terminals) {
            const piece = pieces.get(point.join(','));
            if (!piece) throw new Error(`Missing ${kind} behind terminal at ${point.map(v => v / 2).join(',')}.`);
            piece.ports.set(dir.join(','), dir);
        }
        const visited = new Set();
        const queue = [pieces.values().next().value];
        for (const piece of queue) {
            if (visited.has(piece)) continue;
            visited.add(piece);
            queue.push(...piece.neighbors);
        }
        if (visited.size !== pieces.size) throw new Error(`Disconnected ${kind} run.`);

        for (const piece of pieces.values()) {
            const option = orientations[kind].get(directionKey([...piece.ports.values()]));
            const [x, y, z] = piece.point.map(v => v / 2);
            if (!option) throw new Error(`No ${kind} fitting for the native ports at ${x},${y},${z}.`);
            addDevice(option.prefab, x, y, z, { rotation: option.rotation, color: kind === 'cable' ? 'Red' : 'White' });
        }
    }

    return { route, port, emit };
}

const on = { OnOff: 1 };
const closedDoor = { stage: 2, rotation: [0, 90, 0], interactions: { OnOff: 1, Open: 0, Lock: 0, Mode: 0 } };

export function furnishStation({ addDevice }) {
    const fabrication = makeUtilityRun('cable');
    const lifeSupport = makeUtilityRun('cable');
    const recovery = makeUtilityRun('pipe');

    addDevice('StructureRTG', -58, 2003.5, -8, { rotation: [0, 0, 180], name: 'Fabrication Creative RTG' });
    fabrication.route([[-58, 2003, -8], [-58, 2002, -8], [-41.5, 2002, -8]]);
    fabrication.port([-58, 2003, -8], up);
    for (const [prefab, x, name] of [
        ['StructureAutolathe', -55, 'Workshop autolathe'],
        ['StructureElectronicsPrinter', -51, 'Workshop electronics printer'],
        ['StructureHydraulicPipeBender', -47, 'Workshop hydraulic pipe bender'],
    ]) {
        addDevice(prefab, x, 2002, -7.5, { stage: 5, name });
        // The native controls and both cable sockets face the aisle. Bring the feed
        // around from the wall through the center, then approach the sockets sideways.
        fabrication.route([[x, 2002, -8], [x, 2002, -7]]);
        fabrication.route([[x - 0.5, 2002, -7], [x + 0.5, 2002, -7]]);
        fabrication.port([x - 0.5, 2002, -7], south);
        fabrication.port([x + 0.5, 2002, -7], south);
    }

    addDevice('StructureComputerBigScreenWallMounted', -42, 2003.5, -8, {
        stage: 1, name: 'Fabrication computer', interactions: on, items: ['MotherboardLogic'],
    });
    for (const x of [-42.5, -41.5]) {
        fabrication.route([[x, 2002, -8], [x, 2003, -8]]);
        fabrication.port([x, 2003, -8], up);
    }
    for (const x of [-57, -52, -45]) {
        addDevice('StructureWallLight', x, 2004.5, -8, { interactions: on });
        fabrication.route([[x, 2002, -8], [x, 2004, -8]]);
        fabrication.port([x, 2004, -8], up);
    }
    addDevice('StructureStorageLocker', -60, 2002, -4.5, { rotation: [0, 90, 0], name: 'Workshop materials' });
    addDevice('StructureStorageLocker', -60, 2002, -2, { rotation: [0, 90, 0], name: 'Workshop tools' });
    addDevice('StructureShortLocker', -59, 2002, 10, { rotation: [0, 180, 0], name: 'Workshop spare parts' });
    addDevice('StructureShelf', -59, 2003.5, 10, { rotation: [0, 180, 0] });
    addDevice('StructureShelf', -59, 2004.5, 10, { rotation: [0, 180, 0] });

    addDevice('StructureRTG', -58, 2003.5, 10, { rotation: [0, 180, 180], name: 'Hub life support Creative RTG' });
    lifeSupport.route([[-58, 2003, 10], [-58, 2002, 10], [-36.5, 2002, 10], [-36.5, 2002, 2]]);
    lifeSupport.port([-58, 2003, 10], up);

    addDevice('StructureAirlock', -38, 2003, 1, { ...closedDoor, name: 'Hub habitat airlock' });
    addDevice('StructureAirlock', -34, 2003, 1, { ...closedDoor, name: 'Hub EVA airlock' });
    lifeSupport.route([[-37.5, 2002, 2], [-33.5, 2002, 2]]);
    for (const x of [-37.5, -33.5]) {
        lifeSupport.route([[x, 2002, 2], [x, 2002, 0.5]]);
        lifeSupport.port([x, 2002, 0.5], west);
        lifeSupport.port([x, 2002, 1.5], west);
    }

    addDevice('StructureActiveVent', -35, 2003.5, 2, {
        rotation: [0, 180, 180], name: 'Hub airlock gas recovery', interactions: { OnOff: 0, Mode: 0 },
    });
    lifeSupport.route([[-35, 2002, 2], [-35, 2003, 2]]);
    lifeSupport.port([-35, 2003, 2], up);

    addDevice('StructurePassiveVent', -38, 2003.5, 4, { rotation: [0, 270, 180], name: 'Hub recovery vent' });
    recovery.route([[-38, 2004, 4], [-38, 2004, 2], [-35, 2004, 2]]);
    recovery.port([-38, 2004, 4], down);
    recovery.port([-35, 2004, 2], down);

    addDevice('StructureGasSensor', -36, 2003.5, 0, { name: 'Hub airlock pressure' });
    lifeSupport.route([[-36.5, 2002, 2], [-36.5, 2002, 0], [-36, 2002, 0], [-36, 2003, 0]]);
    lifeSupport.port([-36, 2003, 0], up);

    addDevice('StructureWallLight', -36, 2003.5, 2, { rotation: [0, 180, 0], interactions: on });
    lifeSupport.route([[-36, 2002, 2], [-36, 2003, 2]]);
    lifeSupport.port([-36, 2003, 2], up);
    for (const x of [-54, -43]) {
        addDevice('StructureWallLight', x, 2004.5, 10, { rotation: [0, 180, 0], interactions: on });
        lifeSupport.route([[x, 2002, 10], [x, 2004, 10]]);
        lifeSupport.port([x, 2004, 10], up);
    }

    // Keep the vertical utility feed on the perimeter, off the crew access shaft.
    lifeSupport.route([[-58, 2002, 10], [-58, 2002, 9.5], [-58, 2008, 9.5], [-58, 2008, 10], [-41, 2008, 10]]);
    for (const [x, name, motherboard] of [
        [-55, 'Flight operations computer', 'MotherboardMap'],
        [-46, 'Systems operations computer', 'MotherboardLogic'],
    ]) {
        addDevice('StructureComputerBigScreenWallMounted', x, 2009, 10, {
            stage: 1, rotation: [0, 180, 0], name, interactions: on, items: [motherboard],
        });
        for (const shift of [-0.5, 0.5]) {
            lifeSupport.route([[x + shift, 2008, 10], [x + shift, 2008.5, 10]]);
            lifeSupport.port([x + shift, 2008.5, 10], up);
        }
    }

    addDevice('StructureConsole', -51, 2009, 10, {
        stage: 1, rotation: [0, 180, 0], name: 'Habitat atmosphere display', interactions: on, items: ['CircuitboardGasDisplay'],
    });
    addDevice('StructureGasSensor', -52, 2009, 10, { rotation: [0, 180, 0], name: 'Habitat atmosphere sensor' });
    for (const x of [-51, -52]) {
        lifeSupport.route([[x, 2008, 10], [x, 2008.5, 10]]);
        lifeSupport.port([x, 2008.5, 10], up);
    }

    for (const x of [-58, -41]) {
        addDevice('StructureWallLight', x, 2010.5, 10, { rotation: [0, 180, 0], interactions: on });
        lifeSupport.route([[x, 2008, 10], [x, 2010, 10]]);
        lifeSupport.port([x, 2010, 10], up);
    }
    addDevice('StructureWallLight', -56, 2010.5, -8, { interactions: on });
    lifeSupport.route([[-58, 2008, 10], [-58, 2008, -8], [-56, 2008, -8], [-56, 2010, -8]]);
    lifeSupport.port([-56, 2010, -8], up);

    addDevice('StructureStorageLocker', -60, 2008, -4, { rotation: [0, 90, 0], name: 'Crew locker port' });
    addDevice('StructureStorageLocker', -60, 2008, -1.5, { rotation: [0, 90, 0], name: 'Crew locker starboard' });
    for (const [index, x] of [-57, -53, -49, -45].entries()) {
        addDevice('StructureSingleBed', x, 2008, -7, { name: `Crew bunk ${index + 1}` });
    }
    addDevice('StructureShelf', -57, 2009.5, -8);
    addDevice('StructureShelf', -53, 2009.5, -8);
    addDevice('StructureShelf', -49, 2009.5, -8);
    addDevice('StructureShelf', -45, 2009.5, -8);
    addDevice('StructureChairThickDouble', -54, 2008, 6, { color: 'Blue' });
    addDevice('StructureSmallTableDinnerSingle', -54.5, 2008, 7, { name: 'Crew mess table' });
    addDevice('StructureChairThickDouble', -55.5, 2008, 8, { rotation: [0, 180, 0], color: 'Blue' });
    addDevice('StructureChairThickSingle', -46, 2008, 8, { name: 'Flight operations seat' });
    addDevice('StructureChairThickSingle', -49, 2008, 8, { name: 'Systems operations seat' });

    for (const y of [2003, 2005, 2007, 2009]) {
        addDevice('StructureLadder', -49, y, 2, { rotation: [0, 180, 0] });
    }

    fabrication.emit(addDevice);
    lifeSupport.emit(addDevice);
    recovery.emit(addDevice);
}
