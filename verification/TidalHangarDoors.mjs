// node verification/TidalHangarDoors.mjs (Node 22+)
// Run the shipped IC10, including its jumps and yields, with simulated devices.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { crc32 } from 'node:zlib';

function load(script, source = readFileSync(new URL('../tools/' + script + '.ic10', import.meta.url), 'utf8')) {
  const lines = source.trimEnd().split(/\r?\n/);
  assert(lines.length <= 128 && Buffer.byteLength(source) <= 4096);
  const labels = new Map();
  const program = lines.map((line, i) => {
    const tokens = line.split('#')[0].match(/HASH\("[^"]+"\)|\S+/g) ?? [];
    if (tokens[0]?.endsWith(':')) {
      labels.set(tokens[0].slice(0, -1), i);
      return [];
    }
    return tokens;
  });
  return {program, labels, script};
}
const tidal = load('TidalHangarDoors');
const hash = text => crc32(text) | 0;
const station = () => ({
  PrefabHash: hash('StructureTidalWeatherStation'), name: hash('Tide Sensor'),
  Power: 1, On: 1, Error: 0, Mode: 0, Time: 720,
});
const gate = () => ({
  PrefabHash: hash('StructureAirlockGate'), name: hash('Tide Gate'),
  Power: 1, On: 1, Open: 0, Idle: 1,
});
const branches = {
  beq: (a, b) => a === b, bne: (a, b) => a !== b,
  blt: (a, b) => a < b, bge: (a, b) => a >= b, bgt: (a, b) => a > b, ble: (a, b) => a <= b,
  beqz: a => a === 0, bnez: a => a !== 0, bltz: a => a < 0, bnan: Number.isNaN,
};
const reduce = (values, op) => {
  const sum = values.reduce((a, b) => a + b, 0);
  switch (op) {
    case 'Sum': return sum;
    case 'Average': return sum / values.length;
    case 'Minimum': return values.length ? Math.min(...values) : 0;
    case 'Maximum': return Math.max(...values);
    default: assert.fail(op);
  }
};
let polls = 0, maxSteps = 0;
function chip(devices, {program, labels, script} = tidal) {
  const registers = new Float64Array(16);
  const constants = new Map(), aliases = new Map();
  const register = name => {
    const ref = aliases.get(name) ?? name;
    assert.match(ref, /^r([0-9]|1[0-5])$/);
    return Number(ref.slice(1));
  };
  const value = token => {
    if (constants.has(token)) return constants.get(token);
    if (token.startsWith('HASH("')) return hash(token.slice(6, -2));
    if (Number.isFinite(+token)) return +token;
    return registers[register(token)];
  };
  const named = (prefab, name) => devices.filter(d =>
    d.PrefabHash === value(prefab) && d.name === value(name));
  let pc = 0;
  return function tick() {
    let status;
    const awake = new Set(devices.filter(d => d.On && d.Power));
    for (let steps = 1; steps <= 64; ++steps) {
      const [op, a, b, c, d, e] = program[pc++];
      switch (op) {
        case undefined: break; // Count even blank lines and labels against the tick budget.
        case 'alias': aliases.set(a, b); break;
        case 'define': constants.set(a, value(b)); break;
        case 'move': registers[register(a)] = value(b); break;
        case 'add': registers[register(a)] = value(b) + value(c); break;
        case 'sub': registers[register(a)] = value(b) - value(c); break;
        case 'sgt': registers[register(a)] = Number(value(b) > value(c)); break;
        case 'seq': registers[register(a)] = Number(value(b) === value(c)); break;
        case 'sne': registers[register(a)] = Number(value(b) !== value(c)); break;
        case 'j': pc = labels.get(a); break;
        case 'lbn':
          registers[register(a)] = reduce(named(b, c).map(device => {
            assert(c && d in device, 'unsupported logic read ' + d);
            return device[d];
          }), e);
          break;
        case 'sbn':
          if (c === 'SoundAlert' && d === 'Sound.Alarm1') break;
          assert(['Open', 'On'].includes(c));
          for (const device of named(a, b)) {
            if (device[c] === value(d)) continue;
            if (c === 'Open') {
              if (!awake.has(device)) continue;
              device.Idle = 0; // Open changes first. Complete each animation independently.
            }
            device[c] = value(d);
          }
          break;
        case 's':
          assert.equal(a + '.' + b, 'db.Setting');
          status = value(c);
          break;
        case 'yield':
          if (script === 'TidalHangarDoors') assert.notEqual(status, undefined);
          ++polls;
          maxSteps = Math.max(maxSteps, steps);
          return status;
        default:
          assert(op in branches, 'unsupported opcode ' + op);
          if (branches[op](value(a), c ? value(b) : undefined)) pc = labels.get(c ?? b);
      }
    }
    assert.fail('Exceeded the 64-step IC tick before yield');
  };
}

function setup() {
  const sensor = station(), left = gate(), right = gate();
  const devices = [sensor, left, right];
  const tick = chip(devices);
  const state = (on, open) => {
    for (const door of [left, right]) assert.deepEqual([door.On, door.Open], [on, open]);
  };
  function openAndSleep() {
    assert.equal(tick(), -3); // First sample cannot prove that the clock works.
    state(1, 0);
    sensor.Time -= 0.5;
    assert.equal(tick(), 0);
    state(1, 1);
    left.Idle = 1;
    for (let i = 0; i < 6; ++i) {
      sensor.Time -= 0.5;
      assert.equal(tick(), 0);
      state(1, 1);
    }
    right.Idle = 1;
    sensor.Time -= 0.5;
    tick();
    state(1, 1);
    sensor.Time -= 0.5;
    tick();
    state(0, 1);
  }
  return {sensor, devices, left, right, tick, state, openAndSleep};
}

{
  const {devices, sensor, left, right, tick, state, openAndSleep} = setup();
  const other = {...gate(), name: hash('Storage')};
  devices.push(other, {...station(), name: hash('Other Sensor'), Mode: 2},
    {...station(), PrefabHash: hash('StructureWeatherStation'), Mode: 2});
  openAndSleep();
  assert.deepEqual(other, {...gate(), name: hash('Storage')});
  for (let i = 0; i < 500; ++i) {
    sensor.Time -= 0.5;
    assert.equal(tick(), 0);
    state(0, 1);
  }
  sensor.Mode = 1;
  assert.equal(tick(), 1); // Warning wins even before Time catches up.
  state(1, 1);
  sensor.Mode = 0;
  sensor.Time = 30;
  assert.equal(tick(), 1);
  state(1, 0);
  left.Idle = right.Idle = 1;
  sensor.Time = 0;
  sensor.Mode = 2;
  for (let i = 0; i < 50; ++i) {
    assert.equal(tick(), 2); // Includes the wake, even if another storm starts.
    state(1, 0);
  }
  sensor.Mode = 0;
  assert.equal(tick(), 1);
  state(1, 0);
  sensor.Time = 1000;
  openAndSleep();
}
for (const failure of [{Power: 0}, {On: 0}, {Error: 1}, {Mode: 3}, {Mode: NaN},
    {Time: -1}, {Time: NaN}, {Time: Infinity}, {name: hash('Wrong')},
    {PrefabHash: hash('StructureWeatherStation')}, 'missing', 'duplicate']) {
  const {devices, sensor, tick, state, openAndSleep} = setup();
  openAndSleep();
  if (failure === 'missing') devices.shift();
  else if (failure === 'duplicate') devices.push(station());
  else Object.assign(sensor, failure);
  assert.equal(tick(), -1);
  state(1, 1);
  assert.equal(tick(), -1);
  state(1, 0);
}
{
  const {sensor, tick, state, openAndSleep} = setup();
  openAndSleep();
  assert.equal(tick(), 0);
  assert.equal(tick(), 0);
  assert.equal(tick(), -1);
  assert.equal(tick(), -1);
  state(1, 0);
  sensor.Time += 100;
  assert.equal(tick(), -3);
  state(1, 0);
  sensor.Time -= 0.25;
  assert.equal(tick(), 0);
  state(1, 1);
}
{
  const {devices, sensor, left, right, tick, state} = setup();
  devices.splice(1);
  assert.equal(tick(), -2);
  left.On = right.On = 0;
  devices.push(left, right);
  assert.equal(tick(), -3);
  state(1, 0);
  sensor.Time -= 0.5;
  left.On = right.On = 0;
  assert.equal(tick(), 0);
  state(1, 0);
  sensor.Mode = 2; // New danger between wake and opening must cancel the pending motion.
  assert.equal(tick(), 2);
  state(1, 0);
}
console.log('TidalHangarDoors passed:', polls, 'polls,', maxSteps, 'maximum steps,', tidal.program.length, 'lines');
const tidalPolls = polls;
for (const example of ['WaveDoors', 'TurbineShelter', 'WeatherDoorControl']) {
  const sensor = {...station(), PrefabHash: hash('StructureWeatherStation'), Setting: 0,
    Mode: 2, NextWeatherHash: hash('Rain'), NextWeatherEventTime: -5, Output: 0};
  const door = gate();
  if (example === 'TurbineShelter') door.PrefabHash = hash('StructureAirlock');
  const devices = [sensor, door];
  const tick = chip(devices, load(example));
  tick(); // Two of the examples yield before polling.
  tick();
  assert.equal(door.Open, 1, example + ' should allow rain');
  for (const invalid of [-1, 0, 30, NaN, Infinity]) {
    door.Open = 1;
    sensor.Time = invalid;
    tick();
    assert.equal(door.Open, 0, example + ' ignored Time ' + invalid);
  }
  sensor.Time = 45;
  sensor.NextWeatherHash = hash('Wave');
  sensor.Mode = 1;
  tick();
  assert.equal(door.Open, 0, example + ' ignored wave hash');
  sensor.NextWeatherHash = hash('MillerTideDawnGale');
  tick();
  assert.equal(door.Open, Number(example !== 'WeatherDoorControl'), example + ' gale handling');
  sensor.NextWeatherHash = 0;
  devices.push({...sensor});
  door.Open = 1;
  tick();
  assert.equal(door.Open, 0, example + ' ignored duplicate sensors');
  devices.splice(0, 1);
  devices.pop();
  door.Open = 1;
  tick();
  assert.equal(door.Open, 0, example + ' ignored missing sensor');
}
console.log('Standard station examples passed:', polls - tidalPolls, 'polls');

// Run the actual text printed in Stationpedia, including both optional rule edits.
const xml = readFileSync(new URL('../Mod/GameData/Language/English.xml', import.meta.url), 'utf8').replaceAll('\r', '');
const page = key => xml.split('<Key>' + key + '</Key>')[1].split('</StationpediaPage>')[0];
const ids = page('MillerTideStormIDs'), doors = page('MillerTideWeatherDoors');
const stationText = xml.split('<Key>StructureWeatherStation</Key>')[1].split('</RecordThing>')[0];
const stormNames = ['Wave', 'MillerTideDawnGale', 'MillerTideSuperstorm', 'Rain', 'MillerTideOceanFog',
  'MillerTideDeadCalm', 'MillerTideAsteroidShower', 'MillerTideSolarStorm', 'Snow'];
for (const text of [ids, stationText]) {
  const rows = [...text.matchAll(/HASH\("([A-Za-z]+)"\) = (-?\d+)/g)];
  assert.deepEqual(rows.map(row => row[1]).sort(), [...stormNames].sort());
  for (const [, id, number] of rows) assert.equal(+number, hash(id), id);
}
const snippet = text => text.match(/^define WS [\s\S]*?^j loop$/m)[0];
const outdoor = () => ({...station(), PrefabHash: hash('StructureWeatherStation'), Setting: 0,
  NextWeatherHash: 0, NextWeatherEventTime: 0});
const display = outdoor();
const tableRows = [...page('MillerTideStormLookup').matchAll(/\{LINK:(MillerTide\w+Hash);[^}]+\}\{POS:32%\}(-?\d+)\{POS:57%\}(\w+)/g)];
assert.deepEqual(tableRows.map(row => row[3]).sort(), [...stormNames].sort());
for (const [, key, number, id] of tableRows) {
  assert.equal(+number, hash(id), id);
  const card = page(key);
  assert(card.includes('HASH("' + id + '")</b> = ' + number));
  const rule = card.match(/^seq r3 r1 HASH\("[A-Za-z]+"\)$/m)[0];
  const evaluate = chip([display], load(key, snippet(ids).replace('s db Setting r1', rule + '\ns db Setting r3')));
  evaluate();
  for (const event of ['', ...stormNames]) {
    display.NextWeatherHash = event ? hash(event) : 0;
    assert.equal(evaluate(), Number(event === id), key + ' vs ' + event);
  }
}
console.log('Storm lookup passed: 9 signed IDs and 90 IC10 comparisons.');
const monitor = chip([display], load('Forecast display', snippet(ids)));
const galeCheck = ids.match(/^seq r3 r1 HASH\("MillerTideDawnGale"\)$/m)[0];
const alarm = chip([display], load('Gale test', snippet(ids).replace('s db Setting r1', galeCheck + '\ns db Setting r3')));
monitor();
alarm();
for (const id of stormNames) {
  display.NextWeatherHash = hash(id);
  assert.equal(monitor(), hash(id));
  assert.equal(alarm(), Number(id === 'MillerTideDawnGale'));
}
const starter = snippet(doors);
const extra = starter.replace('move r1 1', doors.match(/^beq r0 HASH\("Rain"\) drive$/m)[0] + '\nmove r1 1')
  .replace('move r2 1', doors.match(/^beq r0 HASH\("MillerTideSuperstorm"\) drive$/m)[0] + '\nmove r2 1');
for (const example of [load('Starter', starter), load('Extra rules', extra), load('WaveAndGaleDoors')]) {
  const sensor = outdoor(), a = gate(), b = {...gate(), name: hash('Storm Gate')};
  const tick = chip([sensor, a, b], example);
  const check = (id, seconds, openA, openB) => {
    sensor.NextWeatherHash = id ? hash(id) : 0;
    // Allow a new clock sample and a motor wake tick.
    for (let i = 0; i < 4; i++) {
      sensor.Time = seconds > 0 ? seconds - i * 0.5 : seconds;
      tick();
      a.Idle = b.Idle = 1;
    }
    assert.deepEqual([a.Open, b.Open], [openA, openB], example.script + ' ' + id);
  };
  const custom = Number(example.script === 'Extra rules');
  check('', 800, 1, 1);
  if (example.script === 'WaveAndGaleDoors') assert.deepEqual([a.On, b.On], [0, 0]);
  check('Rain', 700, 1 - custom, 1 - custom);
  check('MillerTideSuperstorm', 600, 1, 1 - custom);
  check('MillerTideOceanFog', 500, 1, 1);
  check('MillerTideDawnGale', 100, 1, 0);
  check('MillerTideDawnGale', 30, 0, 0);
  check('Wave', 0, 0, 0);
  check('MillerTideDawnGale', 1100, 1, 0);
  check('', 1050, 1, 1);
  sensor.On = 0;
  check('', 950, 0, 0);
  sensor.On = 1;
  sensor.Setting = hash('Rain');
  check('', 900, 0, 0);
  sensor.Setting = 0;
  check('', -1, 0, 0);
}
console.log('Stationpedia passed: signed hashes, live display, door rules and WaveAndGaleDoors.');
