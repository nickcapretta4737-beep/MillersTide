import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { buildField, iceClustersFor } from './OrbitalAsteroids.mjs';
import { deepIceFor, iceFor, iceCatalog } from './OrbitalIce.mjs';

// Read the generated world coordinates directly. Some varieties also have
// an outcrop below the equator. Preserve every root, including repeats.
const layout = readFileSync(new URL('../runtime/TideAsteroidLayout.Generated.cs', import.meta.url), 'utf8');
const catalog = new Map(iceCatalog.map(item => [item.id, item]));
const iceRoots = new Map();
let group;
for (const line of layout.split('[] OrePatches =')[1].split(/\r?\n/)) {
    const heading = line.match(/^\s*\/\/ (.+)$/);
    if (heading) {
        group = [];
        iceRoots.set(heading[1], group);
    }
    const patch = line.match(/^\s*\(new Vector3Int\((-?\d+), (-?\d+), (-?\d+)\), "(\w+)"/);
    if (patch && catalog.has(patch[4])) group.push({ id: patch[4], xyz: patch.slice(1, 4).map(Number) });
}

const gameData = readFileSync(new URL('../Mod/GameData/MillerTideOrbitalDeep.xml', import.meta.url), 'utf8');
const version = readFileSync(new URL('../Mod/About/About.xml', import.meta.url), 'utf8').match(/<Version>([\d.]+)<\/Version>/)[1];
const groups = new Map([...gameData.matchAll(/<DeepMinables Id="(\w+)">[^]*?<ReagentMix ([^>]*)\/>/g)]
    .map(([, id, mix]) => [id, [...mix.matchAll(/(\w+)="([\d.]+)"/g)]
        .map(([, ore, fraction]) => [ore, Math.round(Number(fraction) * 10000)]).sort((a, b) => b[1] - a[1])]));
const dock = [1, 2001, 1];
const sites = buildField().map(rock => {
    const { name, profile, center, ores } = rock;
    const roots = iceRoots.get(name), expected = iceClustersFor(rock);
    if (roots?.length !== expected.length || roots.some(({ id, xyz }, i) =>
        id !== expected[i].id || xyz.some((n, j) => n < rock.min[j] || n > rock.max[j])))
        throw new Error('Regenerate the orbital layout before building the atlas for ' + name);
    const ice = iceFor(rock).map(({ id }) => ({
        id, roots: roots.filter(root => root.id === id).map(root => root.xyz)
    }));
    const deep = deepIceFor(rock).map(item => item.id);
    if (new Set(deep).size !== 3 || deep.some(id => !ice.some(e => e.id === id)) ||
        ice.some(e => !e.roots.some(xyz => xyz[1] > center[1]))) throw new Error('Incomplete ice survey for ' + name);
    const mix = groups.get(profile);
    if (!mix || mix.length !== Object.keys(ores).length || mix.some(([ore]) => !ores[ore]) ||
        mix.reduce((sum, [, units]) => sum + units, 0) !== 10000) throw new Error('Check the deep ore mix for ' + name);
    const distance = Math.hypot(...center.map((value, axis) => value - dock[axis]));
    return { name, center, mix, distance, ice, deep };
}).sort((a, b) => a.distance - b.distance);
if (sites.length !== 48 || groups.size !== sites.length) throw new Error('Incomplete asteroid field.');

function atlas(sites, dock, catalog) {
    const byId = id => document.getElementById(id);
    const search = byId('search'), ore = byId('ore'), order = byId('order'), list = byId('list');
    const colors = { Iron: '#fa987b', Copper: '#ffc08b', Nickel: '#8cd5ab', Silicon: '#66e4ef',
        Gold: '#ffdb6f', Cobalt: '#85adff', Silver: '#e3edf8', Lead: '#c5a5f1', Uranium: '#d6f878' };
    const code = id => String(id + 1).padStart(2, '0');
    const meters = n => Math.round(n).toLocaleString('en-US') + ' m';
    const percent = n => (n / 100).toFixed(2) + '%';
    const iceFilter = byId('ice'), source = byId('source');
    const appearance = { Ice: 'Water ice', Oxite: 'Oxite', Volatiles: 'Volatiles', Nitrice: 'Nitrice' };
    const kind = { standard: 'Standard ice', rocket: 'Space ice', pure: 'Pure ice' };
    const readable = name => name.replace(/([a-z])([A-Z])/g, (_, end, initial) => end + ' ' + initial.toLowerCase());
    const ingredients = item => Object.entries(item.gas ?? {}).filter(([key]) => key !== 'TemperatureC');
    const recipe = item => ingredients(item).map(([key, mol]) => mol + ' mol ' + readable(key)).join(' · ') +
        (item.gas?.TemperatureC == null ? '' : ' · Melts at ' + item.gas.TemperatureC + ' °C');
    function addGroup(title, options) {
        const group = document.createElement('optgroup');
        group.label = title;
        for (const [key, label] of options) group.append(new Option(label, key));
        iceFilter.append(group);
    }
    const all = Object.values(catalog);
    const gases = [...new Set(all.flatMap(item => ingredients(item).map(([key]) => key)))].sort();
    for (const [key, label] of Object.entries(kind)) {
        if (key === 'rocket') addGroup('Space ice by ingredient', gases.map(name => [name, 'Contains ' + readable(name)]));
        addGroup(label, all.filter(item => item.kind === key).map(item => [item.id, item.label]));
    }
    function matches(id) {
        return !iceFilter.value || iceFilter.value === id || ingredients(catalog[id]).some(([key]) => key === iceFilter.value);
    }
    function matchAt(site, id) {
        return matches(id) && (source.value !== 'deep' || site.deep.includes(id));
    }
    function surveyIce(site) {
        byId('survey-title').textContent = site.name + ' · Ice outcrops';
        byId('deep').innerHTML = site.deep.map(id => '<a href="#' + id + '">' + catalog[id].label + '</a>').join('');
        const priority = entry => (matchAt(site, entry.id) ? 2 : 0) + Number(site.deep.includes(entry.id));
        const jump = byId('jump');
        const matchCount = site.ice.filter(entry => matchAt(site, entry.id)).length;
        jump.textContent = !iceFilter.value ? 'See all surface ice coordinates ↓' :
            'See ' + matchCount + ' matching ice ' + (matchCount === 1 ? 'variety' : 'varieties') + ' below ↓';
        byId('finds').innerHTML = site.ice.slice().sort((a, b) => priority(b) - priority(a)).map(({ id, roots }) => {
            const item = catalog[id];
            const highlighted = iceFilter.value && matchAt(site, id);
            const target = site.deep.includes(id) ? 'Surface + deep' : 'Surface';
            const name = item.label + (item.gas ? ' · ' + kind[item.kind] : '');
            const label = item.kind === 'standard' ? 'Standard ice' : 'Looks like ' + appearance[item.type];
            const locations = roots.map(([x, y, z]) => '<div class="location"><small>' +
                (y > site.center[1] ? 'Upper' : 'Lower') + '</small><span class="mono">' +
                [x, y, z].join('  ') + '</span></div>').join('');
            return '<article id="' + id + '" class="' + (highlighted ? 'hit' : '') + '"><div class="tag">' + target +
                '</div><b>' + name + '</b><p>' + label + '</p>' + (item.gas ? '<p class="recipe">' +
                recipe(item) + '</p>' : '') + '<div class="locations">' + locations + '</div></article>';
        }).join('');
    }
    const points = [];
    const pos = ([x, , z]) => [350 + (x - dock[0]) * 0.18, 350 - (z - dock[2]) * 0.18];
    const ratio = site => site.mix.find(([type]) => type === ore.value)?.[1] || 0;
    for (const name of Object.keys(colors).sort()) ore.add(new Option(name, name));
    for (const [id, site] of sites.entries()) {
        const [x, z] = pos(site.center);
        const marker = document.createElement('button');
        marker.type = 'button';
        marker.className = 'point mono';
        marker.textContent = code(id);
        marker.style.left = x / 7 + '%';
        marker.style.top = z / 7 + '%';
        marker.title = site.name + ' · ' + meters(site.distance);
        marker.setAttribute('aria-label', marker.title);
        marker.onclick = () => select(id);
        byId('chart').append(marker);
        points.push(marker);
    }
    function select(id) {
        byId('survey').hidden = id < 0;
        points.forEach((point, i) => point.setAttribute('aria-pressed', i === id));
        for (const row of list.children) row.setAttribute('aria-pressed', Number(row.dataset.id) === id);
        const route = byId('route');
        route.style.display = id < 0 ? 'none' : '';
        byId('details').hidden = id < 0;
        byId('empty').hidden = id >= 0;
        if (id < 0) return;
        const site = sites[id], [x, z] = pos(site.center);
        route.setAttribute('x2', x);
        route.setAttribute('y2', z);
        byId('number').textContent = code(id);
        byId('name').textContent = site.name;
        byId('distance').textContent = meters(site.distance);
        byId('coords').innerHTML = site.center.map((n, i) => '<div><small>' + 'XYZ'[i] + '</small>' + n + '</div>').join('');
        byId('mix').innerHTML = site.mix.map(([type, units]) =>
            '<div class="metal"><span>' + type + '</span><div class="bar"><div style="background:' +
            colors[type] + ';width:' + percent(units) + '"></div></div><span class="mono">' + percent(units) + '</span></div>').join('');
        surveyIce(site);
        const item = list.querySelector('[aria-pressed=true]');
        if (item.offsetTop < list.scrollTop || item.offsetTop + item.offsetHeight > list.scrollTop + list.clientHeight)
            list.scrollTop = item.offsetTop - 4;
    }
    function refresh() {
        const query = search.value.toLowerCase().trim();
        const results = sites.map((site, id) => ({ ...site, id })).filter(site =>
            site.name.toLowerCase().includes(query) && (!ore.value || ratio(site)) &&
            site.ice.some(entry => matchAt(site, entry.id)));
        const chosen = catalog[iceFilter.value];
        const explanation = byId('filter-note');
        explanation.hidden = !iceFilter.value;
        if (chosen) explanation.textContent = chosen.label + ' · ' + kind[chosen.kind] +
            (chosen.kind === 'standard' ? '' : ' · Looks like ' + appearance[chosen.type]) +
            (chosen.gas ? ' · Contents per unit · ' + recipe(chosen) : '');
        else if (iceFilter.value) explanation.textContent = 'Space ice containing ' + readable(iceFilter.value) +
            ' · Each recipe lists the amount per unit.';
        byId('rich').disabled = !ore.value;
        if (!ore.value && order.value === 'rich') order.value = 'near';
        if (order.value === 'rich') results.sort((a, b) => ratio(b) - ratio(a));
        if (order.value === 'az') results.sort((a, b) => a.name.localeCompare(b.name));
        byId('count').textContent = results.length + ' / ' + sites.length;
        points.forEach((point, i) => { point.hidden = !results.some(site => i === site.id); });
        list.replaceChildren();
        for (const site of results) {
            const row = document.createElement('button');
            row.className = 'row';
            row.dataset.id = site.id;
            row.innerHTML = '<span class="mono">' + code(site.id) + '</span><b>' + site.name +
                '</b><span class="mono">' + (ore.value ? percent(ratio(site)) : '') +
                '</span><span class="mono">' + meters(site.distance) + '</span>';
            row.onclick = () => select(site.id);
            list.append(row);
        }
        list.scrollTop = 0;
        select(results[0]?.id ?? -1);
    }
    search.oninput = ore.onchange = iceFilter.onchange = source.onchange = order.onchange = refresh;
    byId('reset').onclick = () => {
        search.value = ore.value = iceFilter.value = ''; source.value = 'surface'; order.value = 'near'; refresh();
    };
    refresh();
}

const html = `<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>Miller’s Tide · Asteroid atlas</title>
<style>
*{box-sizing:border-box}
:root{color-scheme:dark;--aqua:#83f8db;--gold:#ffd08c;--muted:#a4bbc6;--line:#28414e}
body{margin:0;background:#08131d;color:#ecf5fa;font:15px/1.45 "Segoe UI",Arial,sans-serif;font-variant-numeric:tabular-nums}
main{width:min(1120px,94%);margin:26px auto}
header,.tools,.heading,.title,.key{display:flex;align-items:center;gap:12px}
header{justify-content:space-between;margin-bottom:22px}
h1,h2,h3,p{margin:0}
h1{font-size:clamp(26px,4vw,40px);font-weight:640;letter-spacing:-.04em;line-height:1.18}
h2{font-size:25px;line-height:1.2;letter-spacing:-.03em}
h3,.tag,small,label{font-size:11px;font-weight:650;text-transform:uppercase;letter-spacing:1.6px;color:var(--muted)}
.tag{color:var(--aqua);margin-bottom:5px}
.mono,#coords{font:14px/1.4 Consolas,"Courier New",monospace}
.dock{color:var(--gold);text-align:right}
.dock small{display:block;letter-spacing:1px;margin-bottom:4px}
input,select,button{font:inherit;color:inherit;border-radius:6px;border:1px solid #395667;background:#112533;cursor:pointer}
input,select,.tools button{padding:9px 12px;min-height:42px;width:100%}
input{cursor:text}
input::placeholder{color:#98b2c2}
select:hover,button:hover{border-color:var(--aqua);background:#193944}
:focus-visible{outline:3px solid white;outline-offset:2px}
.tools{display:grid;grid-template-columns:1.3fr 1fr 1.8fr 1fr 1fr auto;align-items:end;margin-bottom:18px}
.tools>*{min-width:0}
#filter-note{margin:-4px 0 16px;color:var(--aqua)}
.tools label{display:block;margin-bottom:5px}
.layout{display:grid;grid-template-columns:1.55fr 1fr;gap:16px}
section,aside{background:#0d1e2b;border:1px solid var(--line);border-radius:12px;min-width:0}
section{align-self:start;overflow:hidden}
.heading{padding:14px 18px;justify-content:space-between}
#count{color:var(--aqua)}
#chart{position:relative;background:radial-gradient(ellipse at 45% 48%,#143547 0%,#0b2130 54%,#081822 100%);aspect-ratio:1;container-type:inline-size;border-block:1px solid var(--line)}
svg{display:block;width:100%;height:100%}
.point{position:absolute;transform:translate(-50%,-50%);width:4.65%;padding:0;aspect-ratio:1;font-size:clamp(10px,2.1cqw,14px);font-weight:bold;border-radius:50%;background:#163b47;color:#acf1ec;border-color:#579eac;box-shadow:0 0 0 3px #08202d}
.point[aria-pressed=true],.point:hover{background:var(--aqua);color:#0b222e;box-shadow:0 0 0 3px #08202d,0 0 0 4px var(--aqua),0 0 18px #5afdd488;z-index:1}
.key{flex-wrap:wrap;justify-content:space-between;gap:6px;padding:12px 16px;color:var(--muted);font-size:13px}
.key span:first-child{color:var(--gold)}
aside{display:flex;flex-direction:column}
#details,#empty{padding:20px}
.title{margin-bottom:5px}
#number{border-radius:50%;background:var(--aqua);color:#04251f;padding:6px 8px;font-weight:bold}
#distance{color:var(--aqua)}
p{color:var(--muted);font-size:14px}
#coords{display:flex;margin:16px 0 8px;font-size:18px}
#coords div{flex:1;text-align:center;border-left:1px solid var(--line)}
#coords div:first-child{border:0}
#coords small{margin-right:7px}
.note{font-size:13px;text-align:center}
#details h3{margin:23px 0 10px}
.metal{display:grid;grid-template-columns:64px auto 64px;align-items:center;gap:10px;margin-top:5px;font-size:14px}
.metal .mono{text-align:right}
.bar,.bar div{height:7px;border-radius:6px;background:#203b49}
.catalog{border-top:1px solid var(--line);flex:1;display:flex;flex-direction:column;padding-bottom:8px}
#list{overflow:auto;position:relative;flex:1 0 175px;padding:0 8px;scrollbar-color:#456270 transparent}
.row{display:grid;align-items:center;grid-template-columns:25px 1fr auto 70px;text-align:left;width:100%;border:1px solid transparent;background:none;padding:9px;gap:6px;font-size:14px}
.row .mono{color:var(--muted);font-size:13px;text-align:right}
.row span:first-child{color:var(--aqua);text-align:left}
.row[aria-pressed=true]{border-color:#386865;background:#14383d}
#empty{color:var(--gold)}
#deep{display:flex;flex-wrap:wrap;gap:5px 11px;margin:8px 0}
a{color:var(--aqua);text-underline-offset:3px}
a:hover{color:white}
#survey{margin-top:16px;padding:18px}
#survey h2{font-size:21px}
#survey .heading{padding:0 0 8px}
#finds{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:10px;margin-top:14px}
article{display:flex;flex-direction:column;background:#102633;padding:15px;border:1px solid #36505c;border-radius:8px;scroll-margin-top:18px}
article.hit{border-color:var(--aqua);background:#14383d}
article:target{outline:2px solid var(--gold)}
article b{font-size:17px;line-height:1.3}
article p{margin:3px 0}
.recipe{color:#ecf5fa}
.locations{margin-top:auto;padding-top:10px}
.location{padding-top:8px;border-top:1px solid #34515c;display:flex;justify-content:space-between;align-items:center;gap:8px;flex-wrap:wrap}
.location+.location{margin-top:6px}
.location .mono{white-space:pre;color:var(--gold)}
@media(max-width:990px){.tools{grid-template-columns:repeat(3,1fr)}#finds{grid-template-columns:repeat(2,minmax(0,1fr))}}
@media(max-width:630px){#finds{grid-template-columns:1fr}#survey{padding:12px}#survey .heading{align-items:baseline;flex-wrap:wrap}.tools>div:nth-child(3){grid-column:1/-1}.tools button{grid-column:1/-1}}
footer{margin:16px auto;display:flex;gap:16px;align-items:baseline}
footer h3{white-space:nowrap;color:var(--aqua)}
@media(max-width:900px){.layout{grid-template-columns:1.3fr 1fr}#details{padding:14px}.row{grid-template-columns:20px 1fr auto 62px;gap:3px;padding:8px 4px}}
@media(max-width:760px){main{max-width:590px;margin-top:16px}.layout{grid-template-columns:1fr}.tools{grid-template-columns:1fr 1fr;gap:8px}.key{font-size:12px}.dock{font-size:12px}footer{display:block}footer h3{margin-bottom:6px}#list{flex-basis:240px}.point{width:5.4%}.tag{letter-spacing:1px}#coords{font-size:16px}}
</style>
</head>
<body><main>
<header>
<div><div class="tag">Miller’s Tide · @VERSION@</div><h1>Asteroid atlas</h1></div>
<div class="mono dock"><small>Endurance berth</small>X 1 &nbsp; Y 2001 &nbsp; Z 1</div>
</header>
<div class="tools">
<div><label for="search">Asteroid</label><input type="search" id="search" placeholder="Search by name" autocomplete="off"></div>
<div><label for="ore">Deep ore</label><select id="ore"><option value="">All ores</option></select></div>
<div><label for="ice">Ice variety or ingredient</label><select id="ice"><option value="">All ice</option></select></div>
<div><label for="source">Ice source</label><select id="source"><option value="surface">Surface</option><option value="deep">Deep Miner</option></select></div>
<div><label for="order">Sort by</label><select id="order"><option value="near">Nearest first</option><option id="rich" value="rich">Highest share</option><option value="az">Name A–Z</option></select></div>
<button id="reset">Reset filters</button>
</div>
<p id="filter-note" hidden></p>
<div class="layout">
<section>
<div class="heading"><h3>Low orbit · X–Z plane</h3><span id="count" class="mono" aria-live="polite"></span></div>
<div id="chart" role="group" aria-label="Asteroid positions with positive Z up and positive X right">
<svg viewBox="0 0 700 700" aria-hidden="true">
<defs><pattern id="grid" width="45" height="45" x="35" y="35" patternUnits="userSpaceOnUse"><path d="M0 45V0H45" stroke="#7997ac" opacity=".22" fill="none"/></pattern></defs>
<rect width="700" height="700" fill="url(#grid)"/>
<g fill="none" stroke="#527786" stroke-width="1.1">
<path d="M24 350H676M350 24V676"/>
<circle cx="350" cy="350" r="90"/><circle cx="350" cy="350" r="180"/><circle cx="350" cy="350" r="270"/>
</g>
<g font-family="Consolas, monospace" font-size="17" font-weight="bold" fill="#acc7d0" text-anchor="middle">
<text x="350" y="19">+Z</text><text x="350" y="693">−Z</text><text x="685" y="356">+X</text><text x="15" y="356">−X</text>
</g>
<line id="route" x1="350" y1="350" stroke="#83f8db" stroke-width="2" stroke-dasharray="6 4"/>
<path d="M350 338L362 350L350 362L338 350Z" fill="#ffd08c" stroke="#08131d" stroke-width="3"/>
</svg>
</div>
<div class="key"><span>◆ Endurance</span><span>Each ring adds 500 m</span><span>Select a number to inspect</span></div>
</section>
<aside>
<div id="details" aria-live="polite">
<div class="title"><span id="number" class="mono"></span><h2 id="name"></h2></div>
<p><strong id="distance"></strong> from Endurance in a straight line</p>
<div id="coords"></div>
<p class="note">Coordinates mark the rock’s center. Approach from above.</p>
<h3>Dirty Ore · 75% of cycles</h3><div id="mix"></div>
<h3>Deep ice · 25% of cycles</h3>
<p>Each ice cycle yields 3–5 units of one of these equally likely varieties.</p>
<div id="deep"></div>
<a id="jump" href="#survey">See all surface ice coordinates ↓</a>
</div>
<div id="empty" hidden>No asteroids match. Try another name or reset the filters.</div>
<div class="catalog"><div class="heading"><h3>Site directory</h3><small>Dock distance</small></div>
<div id="list"></div></div>
</aside>
</div>
<footer><h3>Survey tip</h3><p>Equip the Deep Miner Cartridge in a tablet. Stand on a broad upper face and check the name and ore mix. If you see “Open orbit”, move toward thicker rock. Both electric and combustion miners need a solid 2 × 2 m footprint with at least 6 m of rock below it.</p></footer>
<section id="survey" aria-labelledby="survey-title">
<div class="heading"><h2 id="survey-title"></h2><a href="#search">Back to filters ↑</a></div>
<p>Each location gives the exposed root’s X, Y, Z in metres. Upper and lower refer to the asteroid’s center height. Space ice recipes show the contents per unit. Similar-looking deposits can contain different mixtures.</p>
<div id="finds"></div>
</section>
<noscript>Enable JavaScript to explore the offline map.</noscript>
</main>
<script>(@APP@)(@SITES@, @DOCK@, @ICE@);</script></body></html>
`.replace('@VERSION@', version).replace('@APP@', () => atlas.toString())
    .replace('@SITES@', JSON.stringify(sites)).replace('@DOCK@', JSON.stringify(dock))
    .replace('@ICE@', JSON.stringify(Object.fromEntries(catalog)));

mkdirSync(new URL('../dist/', import.meta.url), { recursive: true });
writeFileSync(new URL('../dist/MillersTide-Asteroid-Atlas.html', import.meta.url), html);
console.log('Built offline asteroid atlas for ' + sites.length + ' sites on Miller’s Tide ' + version + '.');
