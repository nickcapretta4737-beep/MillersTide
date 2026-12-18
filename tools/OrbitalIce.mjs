// Keep the order of this catalog stable. Vein IDs are persisted in saves.
const standard = [
    ['Ice', 'Water ice'], ['Oxite', 'Oxite'], ['Volatiles', 'Volatiles'], ['Nitrice', 'Nitrice']
];

// Each distinct <Ice> payload in Stationeers' rocketlocations.xml, then Mann's local deposit.
// Values are moles per unit of Space Ice. TemperatureC is an optional phase temperature.
const mixtures = [
    { Helium: 22 },
    { Helium: 24 },
    { Hydrazine: 24 },
    { Hydrogen: 22, Ozone: 2 },
    { LiquidSodiumChloride: 20, Nitrogen: 4, TemperatureC: 357 },
    { Nitrogen: 22, Helium: 2 },
    { NitrousOxide: 10, Oxygen: 14 },
    { NitrousOxide: 14, Oxygen: 4, Nitrogen: 4, Helium: 2 },
    { NitrousOxide: 22, Nitrogen: 2 },
    { Oxygen: 10, CarbonDioxide: 14 },
    { Oxygen: 18, CarbonDioxide: 4, HydrochloricAcid: 2 },
    { Oxygen: 18, CarbonDioxide: 6 },
    { Oxygen: 18, Nitrogen: 4, Helium: 2 },
    { Oxygen: 20, Nitrogen: 2, Helium: 2 },
    { Oxygen: 20, Nitrogen: 4 },
    { Oxygen: 22, CarbonDioxide: 2 },
    { Ozone: 24 },
    { Pollutant: 10, Nitrogen: 12, PollutedWater: 2 },
    { Pollutant: 18, Nitrogen: 4, HydrochloricAcid: 2 },
    { Pollutant: 18, Nitrogen: 4, PollutedWater: 2 },
    { Pollutant: 20, HydrochloricAcid: 4 },
    { Silanol: 22, HydrochloricAcid: 2 },
    { Volatiles: 18, CarbonDioxide: 4, HydrochloricAcid: 2 },
    { Volatiles: 21, Ozone: 2, NitrousOxide: 1 },
    { Volatiles: 22, CarbonDioxide: 2 },
    { Volatiles: 22, Ozone: 2 },
    { Volatiles: 22, Pollutant: 2 },
    { Volatiles: 4, Oxygen: 17, Ozone: 2, NitrousOxide: 1 },
    { Volatiles: 8, CarbonDioxide: 14, HydrochloricAcid: 2 },
    { Water: 10, CarbonDioxide: 12, PollutedWater: 2 },
    { Water: 12, CarbonDioxide: 12 },
    { Water: 12, Nitrogen: 12 },
    { Water: 14, CarbonDioxide: 8, PollutedWater: 2 },
    { Water: 20, CarbonDioxide: 2, PollutedWater: 2 },
    { Water: 20, Nitrogen: 2, PollutedWater: 2 },
    { Water: 22, CarbonDioxide: 2 },
    { Water: 22, PollutedWater: 2 },
    { Nitrogen: 18, CarbonDioxide: 6 }
];

const pure = [
    ['', 'H2O'], ['CarbonDioxide', 'CO2'], ['Nitrogen', 'N2'], ['Nitrous', 'N2O'],
    ['Oxygen', 'O2'], ['Pollutant', 'Pollutant'], ['Volatiles', 'Volatiles'],
    ['LiquidCarbonDioxide', 'Liquid CO2'], ['LiquidNitrogen', 'Liquid N2'],
    ['LiquidNitrous', 'Liquid N2O'], ['LiquidOxygen', 'Liquid O2'],
    ['LiquidPollutant', 'Liquid pollutant'], ['LiquidVolatiles', 'Liquid volatiles'],
    ['Steam', 'Steam'], ['Hydrogen', 'H2'], ['LiquidHydrogen', 'Liquid H2'],
    ['PollutedWater', 'Polluted water'], ['Hydrazine', 'Hydrazine'], ['LiquidHydrazine', 'Liquid hydrazine'],
    ['LiquidAlcohol', 'Alcohol'], ['LiquidSodiumChloride', 'Salt'],
    ['Silanol', 'Silanol'], ['LiquidSilanol', 'Liquid silanol'], ['HydrochloricAcid', 'HCl'],
    ['LiquidHydrochloricAcid', 'Liquid HCl'], ['Ozone', 'O3'], ['LiquidOzone', 'Liquid O3']
];

function visual(gas) {
    switch (gas.replace(/^Liquid/, '')) {
        case 'Oxygen': case 'Ozone': return 'Oxite';
        case 'Hydrogen': case 'Hydrazine': case 'Volatiles': case 'Alcohol': case 'Silanol': return 'Volatiles';
        case 'Nitrous': case 'NitrousOxide': case 'Nitrogen': case 'Pollutant': case 'HydrochloricAcid': return 'Nitrice';
        default: return 'Ice';
    }
}

const prefix = 'MillerTideAsteroid';
const shortNames = { LiquidSodiumChloride: 'Salt', NitrousOxide: 'N2O', Water: 'H2O', Oxygen: 'O2' };
export const iceCatalog = [
    ...standard.map(([type, label]) => ({ kind: 'standard', id: prefix + type, type, label, prefab: 'Item' + type })),
    ...mixtures.map((gas, index) => {
        const number = String(index + 1).padStart(2, '0');
        const main = Object.keys(gas)[0];
        const label = index === mixtures.length - 1 ? "Mann frost" : (shortNames[main] || main) + ' #' + number;
        return { kind: 'rocket', id: prefix + 'Space' + number, type: visual(main), label, prefab: 'ItemSpaceIce', gas };
    }),
    ...pure.map(([suffix, name]) => ({ kind: 'pure', id: prefix + 'PureIce' + suffix, type: visual(suffix),
        label: 'Pure ' + name, prefab: 'ItemPureIce' + suffix }))
];

// Deal shuffled decks round-robin. Every ice occurs in at least two deep surveys,
// and the surface on each rock offers all four common ices and its deep finds.
function shuffle(list, seed) {
    const result = list.slice();
    for (let i = result.length - 1; i > 0; i--) {
        seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0;
        const j = Math.floor((seed / 4294967296) * (i + 1));
        [result[i], result[j]] = [result[j], result[i]];
    }
    return result;
}
const deep = [83, 103, 158].flatMap(seed => shuffle(iceCatalog, seed));
const extra = shuffle(iceCatalog.slice(4), 556219);
export function deepIceFor(rock) {
    const start = 3 * rock.iceIndex;
    const picks = deep.slice(start, start + 3);
    if (!Number.isInteger(start) || picks.length !== 3) throw new Error('Missing deep ice deck for ' + rock.name);
    return picks;
}
export function iceFor(rock) {
    const types = new Set([...iceCatalog.slice(0, 4), ...deepIceFor(rock)]);
    for (let i = 0; types.size < 9; i++) types.add(extra[(rock.iceIndex * 17 + i) % extra.length]);
    return [...types];
}
