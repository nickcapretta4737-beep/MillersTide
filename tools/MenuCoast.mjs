// Offline 4K menu texture. Use the full, uncropped RGB source so the painted
// moon, crest and shore remain registered with TideMenuSurf and TideMenuBreakers.
// node tools/MenuCoast.mjs [source.png] [--verify]
import {readFileSync, writeFileSync} from 'node:fs';
import {inflateSync} from 'node:zlib';
import {createPng} from './GargantuaTexture.mjs';

const source = process.argv.slice(2).find(arg => !arg.startsWith('--')) ??
    new URL('../design/MenuCoast/TidalNightSource.png', import.meta.url);
const target = new URL('../Mod/GameData/Worlds/MillerTide/Textures/TidalNight.png', import.meta.url);
const W = 3840, H = 2160;

// Decode just the artist's non-interlaced RGB8 plate. No runtime decoder
// dependencies or additional textures are shipped with the mod.
function readSource(file) {
    const png = readFileSync(file);
    const w = png.readUInt32BE(16), h = png.readUInt32BE(20);
    if (png.toString('ascii', 1, 4) !== 'PNG' || png[24] !== 8 || png[25] !== 2 ||
        png[28] !== 0 || w !== 1672 || h !== 941)
        throw new Error('Expected the original RGB8 menu plate (1672 x 941).');
    const data = [];
    for (let i = 8; i < png.length;) {
        const n = png.readUInt32BE(i);
        if (png.toString('ascii', i+4, i+8) === 'IDAT') data.push(png.subarray(i+8, i+8+n));
        i += 12 + n;
    }
    const stride = 3*w;
    const raw = inflateSync(Buffer.concat(data), {maxOutputLength: h*(stride+1)});
    const rgb = new Uint8Array(h*stride);
    if (raw.length !== rgb.length+h) throw new Error('Incomplete source.');
    for (let y = 0, p = 0, k = 0; y < h; ++y) {
        const type = raw[k++];
        if (type > 4) throw new Error('Unknown scanline filter.');
        for (let x = 0; x < stride; ++x, ++p) {
            const a = x < 3 ? 0 : rgb[p-3], b = y ? rgb[p-stride] : 0;
            const c = x >= 3 && y ? rgb[p-stride-3] : 0;
            const da = Math.abs(b-c), db = Math.abs(a-c), dc = Math.abs(a+b-2*c);
            const paeth = da <= db && da <= dc ? a : db <= dc ? b : c;
            rgb[p] = raw[k++] + (type === 0 ? 0 : type === 1 ? a : type === 2 ? b :
                type === 3 ? (a+b) >> 1 : paeth);
        }
    }
    return {w,h,rgb};
}

const {w,h,rgb} = readSource(source);
const stride = w*3;
// Two-lobe windowed sinc reconstruction. Precompute the weights for the
// fixed pixel centers, including the half-texel offset at either edge.
function axis(count, size, pitch) {
    const taps = new Int32Array(count*4), weights = new Float64Array(count*4);
    for (let i=0; i<count; i++) {
        const position = (i+.5)*size/count-.5;
        let sum=0;
        for (let j=0; j<4; j++) {
            const tap = Math.floor(position)-1+j;
            const t = (position-tap)*Math.PI;
            taps[i*4+j] = pitch*Math.min(size-1,Math.max(0,tap));
            sum += weights[i*4+j] = t === 0 ? 1 : Math.sin(t)*Math.sin(.5*t)*2/(t*t);
        }
        for (let j=0; j<4; j++) weights[i*4+j] /= sum;
    }
    return {taps,weights};
}

const xAxis = axis(W,w,3), yAxis = axis(H,h,stride);
const horizontal = new Float32Array(W*h*3);
for (let y=0; y<h; y++) {
    for (let x=0; x<W; x++) {
        for (let c=0; c<3; c++) {
            let value=0;
            for (let k=x*4; k<x*4+4; k++) value+=rgb[y*stride+xAxis.taps[k]+c]*xAxis.weights[k];
            horizontal[(y*W+x)*3+c] = value;
        }
    }
}

const result = createPng(W, H, (x, y, pixel) => {
    const a = yAxis.taps[4*y+1]+xAxis.taps[4*x+1];
    const b = yAxis.taps[4*y+1]+xAxis.taps[4*x+2];
    const c = yAxis.taps[4*y+2]+xAxis.taps[4*x+1];
    const d = yAxis.taps[4*y+2]+xAxis.taps[4*x+2];
    for (let i=0; i<3; i++) {
        let value=0;
        for (let k=y*4; k<y*4+4; k++)
            value+=horizontal[(yAxis.taps[k]/stride*W+x)*3+i]*yAxis.weights[k];
        // Constrain the negative filter lobes to the local color envelope.
        // This avoids dark outlines around bright stars and thin foam.
        const lo = Math.min(rgb[a+i],rgb[b+i],rgb[c+i],rgb[d+i]);
        const hi = Math.max(rgb[a+i],rgb[b+i],rgb[c+i],rgb[d+i]);
        pixel[i] = Math.max(lo,Math.min(hi,value))/255;
    }
    pixel[3]=1;
});

if (process.argv.includes('--verify')) {
    if (!result.equals(readFileSync(target))) throw new Error('Menu texture differs from the 4K render.');
} else writeFileSync(target,result);
console.log('4K coast',W,H,result.length,'bytes');
