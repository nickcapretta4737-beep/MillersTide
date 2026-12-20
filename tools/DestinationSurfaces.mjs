// node tools/DestinationSurfaces.mjs [--verify]
// Match TideOrbitalPlanet.CreateSphere. Longitude zero is +X and north is +Y.
import { readFileSync, writeFileSync } from 'node:fs';
import { createPng } from './GargantuaTexture.mjs';

const folder = new URL('../Mod/GameData/Worlds/MillerTide/Textures/', import.meta.url);
const tau = 2 * Math.PI;
const clamp = t => Math.max(0, Math.min(1, t));
const mix = (a,b,t) => a + (b-a)*t;
const fade = t => t*t*(3-2*t);
const smooth = (a,b,t) => fade(clamp((t-a)/(b-a)));
const bell = t => Math.exp(-t*t);
let seed = 0x79be1;
const random = () => (seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0) / 4294967296;
const field = Float32Array.from({length:64**3}, () => 2*random()-1);

// Use a 3D field on unit vectors to keep both the seams and the poles continuous.
function noise(x,y,z) {
    const i = Math.floor(x), j = Math.floor(y), k = Math.floor(z);
    const a = i&63, b = (i+1)&63, c = (j&63)<<6, d = ((j+1)&63)<<6;
    const e = (k&63)<<12, f = ((k+1)&63)<<12;
    const u = fade(x-i), v = fade(y-j);
    return mix(mix(mix(field[a+c+e],field[b+c+e],u), mix(field[a+d+e],field[b+d+e],u),v),
        mix(mix(field[a+c+f],field[b+c+f],u), mix(field[a+d+f],field[b+d+f],u),v),fade(z-k));
}

function fractal(x,y,z, octaves=6, ridged=false) {
    let sum=0, weight=.58;
    for (let n=0; n<octaves; n++) {
        const v = noise(x,y,z);
        sum += weight*(ridged ? .7 - 2*Math.abs(v) : v);
        weight *= .56;
        const prev = x;
        x = 1.67*y + 1.23*z + 17;
        y = 1.67*z - 1.23*y + 21;
        z = 2.074*prev + 11;
    }
    return sum;
}

// Albedo plus local relief. The game supplies the large-scale sun and night side.
function terrain(x,y,z, ice) {
    if (!ice) { x+=4.17; y-=8.45; z+=9.3; }
    const a = x + .22*fractal(3*x, 3*y, 3*z+31);
    const b = y + .28*fractal(3*x+11, 3*y, 3*z);
    const c = z + .26*fractal(3*x, 3*y+19, 3*z);
    const base = fractal(2.6*a, 2.6*b, 2.6*c, 8);
    const ridges = fractal(11*a+6, 12*b, 11*c, 6, true);
    const flecks = fractal(64*x, 64*y, 64*z, 4);
    const wisps = fractal(7*a, 22*b, 7*c, 6);
    if (ice) {
        // Snow shelves over blue ice, split by narrow winding leads.
        const shear = fractal(3.4*a, 3.4*b+13, 3.4*c, 5);
        const shelf = smooth(-.32, .11, base + .11*ridges);
        const snow = smooth(-.15,.46,base + .17*ridges + .045*flecks);
        const cracks = bell(shear/.024)*smooth(-.35,.09,-base)
            + .65*bell((ridges-.12)/.066)*smooth(-.3,.42,shear);
        const mountain = smooth(.03,.33,base)*(.58+ridges);
        const relief = base + .25*shelf + .5*mountain - .19*cracks + .043*flecks;
        const cover = .82*smooth(.04,.53,wisps + .09*flecks);
        const tone = 12*flecks + 18*ridges + 37*snow - 66*cracks;
        return [mix(53+124*shelf+tone,239,cover), mix(113+92*shelf+.79*tone,249,cover),
            mix(145+76*shelf+.6*tone,253,cover), relief*(1-.7*cover)];
    }
    // Sand basins and salt flats cut by an escarpment with branching ridges.
    const belt = bell((base-.14)/.24);
    const high = smooth(.03,.39,base+.14*ridges);
    const mountains = belt*smooth(-.44,.44,ridges);
    const basin = smooth(-.15,-.55,base+.055*flecks);
    const canyon = bell((base+.18)/.028)*smooth(-.27,.21,wisps+.12);
    const dust = smooth(.17,.62,wisps+.05*flecks);
    const relief = base + .8*mountains + .36*high - .29*canyon + .05*flecks;
    const tone = 10*flecks + 44*basin - 83*mountains - 55*canyon;
    return [mix(208+tone-15*high,248,dust),mix(123+.74*tone+24*basin-3*high,221,dust),
        mix(68+.45*tone+42*basin+16*high,182,dust),relief*(1-.57*dust)];
}

function saturn(x,y,z) {
    // Shear the cloud belts around small, elongated storm cells.
    let drift = .008*fractal(9*x,33*y,9*z);
    for (const [cx,cy,cz] of [[.52,.38,.77],[-.41,-.47,.78],[.6,.19,-.77]]) {
        const dx = x*cz-z*cx, dy = 2.5*(y-cy);
        const d = (dx*dx+dy*dy)*95;
        if (x*cx+z*cz>0 && d<8) drift += .4*(dx*Math.sin(d)+dy*Math.cos(d))*Math.exp(-d*.57);
    }
    const lat = y+drift;
    const polar = smooth(.56,1,Math.abs(lat));
    const halo = bell((lat+.04)/.21);
    const clouds = fractal(5*x,56*lat,5*z,5);
    const streak = noise(1.6*x,271*lat,1.6*z);
    const bands = 21*fractal(.2*x,16*lat,.2*z) + 13*noise(.34*x,61*lat,.34*z)
        + 11*clouds + 5*streak + 3*Math.sin(556*lat);
    const ochre = 21*bell((lat-.28)/.034) + 26*bell((lat+.33)/.06) + 11*bell((lat-.63)/.07);
    const tone = bands - ochre;
    return [222 + 25*halo + tone - 103*polar, 191+32*halo+tone-64*polar, 143+35*halo+tone-17*polar,0];
}

// Orient local +Z toward the observer. Refract a bright stellar lane into
// multiple images and compress the outer images into near-tangent arcs.
function wormhole(x,y,z) {
    const depth = Math.abs(z), r = Math.sqrt(x*x+y*y);
    const theta = 2.15*r + 1.28*r**3 + 3.8*r**8;
    const f = Math.sin(theta)/Math.max(.00001,r);
    const a=x*f, b=y*f, c=Math.cos(theta);
    const dust=fractal(7*a,7*b,7*c), grains=fractal(39*a,39*b,39*c,4);
    const plane=.48*a+.86*b+.16*c + .14*dust + .033*grains;
    const cloud=bell(plane/.21)*clamp(.62+.55*grains+.35*dust);
    const core=bell((plane+.076)/.092)*cloud;
    const blue=bell((plane-.13)/.11)*cloud;
    const stars=500*clamp(noise(36*a,36*b,36*c))**17 + 370*clamp(noise(92*a,92*b,92*c))**9 +
        130*clamp(noise(230*a,230*b,230*c))**5;
    const arc=.75+.25*Math.sin(Math.atan2(y,x)*3+4*depth);
    const halo=bell((depth-.31)/.22);
    const ring=bell((depth-.36)/.024)+.58*bell((depth-.28)/.047)+.4*bell((depth-.51)/.012);
    const light=arc*(halo*85+ring*193);
    return [7+stars+62*cloud+143*core+.62*light,
        13+stars+51*cloud+93*core+70*blue+.86*light,
        31+stars+96*cloud+42*core+144*blue+light,0];
}

function globe(kind, width) {
    const height=width/2;
    const pixels=new Float32Array(width*height*4);
    for (let j=0; j<height; j++) {
        const theta=(j+.5)*Math.PI/height, y=Math.cos(theta), rho=Math.sin(theta);
        for (let i=0; i<width; i++) {
            const phi=(i+.5)*tau/width, x=rho*Math.cos(phi), z=rho*Math.sin(phi);
            const channels=kind==='Saturn' ? saturn(x,y,z) : kind==='Wormhole' ? wormhole(x,y,z)
                : terrain(x,y,z,kind==='Mann');
            pixels.set(channels,4*(j*width+i));
        }
    }
    return createPng(width,height,(x,y,p) => {
        const at=4*(y*width+x);
        const left=4*(y*width+(x+width-1)%width);
        const up=y>0 ? at-4*width : at;
        const slope=pixels[at+3]-.63*pixels[left+3]-.37*pixels[up+3];
        const tint=.29*Math.tanh(3.4*slope);
        for(let i=0;i<3;i++) p[i]=clamp(pixels[at+i]*(1+tint)/255);
        p[3]=1;
    });
}

for (const kind of ['Mann','Edmunds','Saturn','Wormhole']) {
    const asset=new URL('Orbit'+kind+'.png',folder);
    const data=globe(kind,kind==='Saturn' ? 1024 : 2048);
    if(process.argv.includes('--verify')) {
        if(!data.equals(readFileSync(asset))) throw Error(kind+' orbital surface is stale');
    } else writeFileSync(asset,data);
    console.log(kind, data.length, 'bytes');
}
