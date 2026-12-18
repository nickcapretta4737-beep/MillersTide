// Miller's Moon occupies previously empty V2 tiles above the existing asteroid band.
// Run with --write to regenerate the tile, deposit roots and checksum for the loader.
import { readFileSync, writeFileSync } from 'node:fs';
import { gzipSync, gunzipSync } from 'node:zlib';
import { terrainTileIndex } from './OrbitalAsteroids.mjs';

const tilePath = tile => new URL('../Mod/GameData/Worlds/MillerTide/Terrain/Terrain' + tile + '.dat', import.meta.url);
const layout = new URL('../runtime/TideLunarLayout.Generated.cs', import.meta.url);
const radius = 1000, layer = 3, sea = layer*1024 + 172, width = 1024;
const {sin, cos, sqrt, min, max, floor, exp} = Math;
const clamp = n => min(1, max(0,n));
const smooth = n => (n=clamp(n), n*n*(3-2*n));
const craters = [[-145,80,60],[95,-191,76],[213,87,49],[-170,-176,40],
    [-30,285,54],[205,-212,34],[-284,14,25],[-204,204,32],[22,126,24],[108,61,17]];
let state = 0x4619cafe;
function rand() {
    state ^= state << 13; state ^= state >>> 17; state ^= state << 5;
    return (state >>> 0)/4294967296;
}
for(let i=0;i<220;i++) {
    const a=rand()*2*Math.PI, r=106+rand()*850;
    craters.push([cos(a)*r,sin(a)*r,5+rand()*15]);
}
// Precompute all columns once. The squared distance test avoids evaluating empty space.
const ores=['Iron','Copper','Silicon','Nickel','Gold','Coal','Iron','Silver','Lead','Uranium','Copper','Silicon','Oxite','Volatiles','Ice','Nitrice'];
const veinId = ore => ore === 'Coal' ? 'MillerTideLunarCoal' : 'MillerTideAsteroid' + ore;
const patches=[], tiles=[], checksums=[];
let size=0, compressed=0;
for (let tx=0;tx<3;tx++) for(let tz=0;tz<3;tz++) {
const ox = tx*1024-2048, oz = tz*1024-2048, tile=terrainTileIndex(tx,tz,layer);
const path=tilePath(tile);
const top = new Float64Array(width*width), bottom = new Float64Array(width*width);
const tunnel = new Float64Array(width*width);
top.fill(-1); bottom.fill(5000);
for(let x=0;x<1024;x++) for(let z=0;z<1024;z++) {
    const i=z*width+x, a=x+ox+768.5, b=z+oz+768.5;
    const r=sqrt(a*a+b*b);
    if(r>=radius) continue;
    const edge=sqrt(1-(r/radius)**2);
    const ridge=sin(a*.053+cos(b*.046)*2)*cos(b*.032)*5 + 2*sin(.113*a-.14*b)+cos(.28*b+.08*a);
    let altitude = 140*sqrt(1-(r/radius)**4);
    let relief=ridge + 13*exp(-((r-634)**2)/550)*(.7+.3*sin(a*.04+b*.026));
    for(const [cx,cz,rad] of craters) {
        const q=((a-cx)**2+(b-cz)**2)/(rad*rad);
        if(q>=2.1) continue;
        const d=sqrt(q);
        relief+=rad*(.115*exp(-((d-1)**2)/.027)-.264*(1-smooth((d-.39)/.57)));
    }
    top[i]=sea+140+smooth((r-72)/30)*(altitude-140+relief*smooth(edge/.5));
    bottom[i]=sea-edge*(136+ridge);
    // Lava tube on the east rim, opening to the outside at both ends.
    const lateral = a-201-13*sin(b*.044);
    if(Math.abs(lateral)<9 && Math.abs(b)<880) tunnel[i]=sqrt(81-lateral*lateral);
}
const levels=[{lo:bottom, hi:top, highBottom:bottom, lowTop:top, hole:tunnel}];
for(let n=512;n>=1;n>>=1) {
    const prev=levels.at(-1), next={};
    for (const key in prev) {
        const output=next[key]=new Float64Array(n*n), input=prev[key];
        const pick = key==='lo'||key==='lowTop'?min:max;
        for(let z=0;z<n;z++) for(let x=0;x<n;x++) {
            const j=2*x+4*z*n;
            output[x+n*z]=pick(input[j],input[j+1],input[j+2*n],input[j+2*n+1]);
        }
    }
    levels.push(next);
}
if(levels[10].hi[0]<0) continue;
const buffer=Buffer.allocUnsafe(96*1024*1024);
let cursor=4,checksum=0;
buffer.writeInt32LE(10);
function hash(v){checksum=Math.imul(checksum^v,257);}
function put(v){buffer[cursor++]=v;hash(v);}
function leaf(d){put(1);put(d);put(d===0?0:6);}
function density(x,y,z){
    const j=x+z*1024;
    let thickness=min(top[j]-y-.5,y+.5-bottom[j]);
    if(tunnel[j]) thickness=min(thickness, Math.abs(y+.5-(sea+96))-tunnel[j]);
    return min(255,max(0,Math.round(127.5+88*thickness)));
}
function visit(x,y,z,k){
    const n=1<<k, l=levels[k], i=(x>>k)+(z>>k)*(1024>>k);
    if(l.hi[i]<=y-1 || l.lo[i]>=y+n+1) return leaf(0);
    if(l.lowTop[i]>=y+n+1 && l.highBottom[i]<=y-1 &&
        (!l.hole[i]||y>sea+106||y+n<sea+86)) return leaf(255);
    if(!k) return leaf(density(x,y,z));
    put(0);
    const h=n>>1;
    for(let c=0;c<8;c++){
        hash(c);
        visit(x+(c&1)*h,y+((c>>1)&1)*h,z+(c>>2)*h,k-1);
    }
}
visit(0,layer*1024,0,10);
if(cursor+4>=buffer.length) throw Error('Overflow');
buffer.writeInt32LE(checksum,cursor);
const bytes=buffer.subarray(0,cursor+4);
for(let row=0;row<24;row++) for(let col=0;col<24;col++){
    const x=col*42+6+floor(rand()*29), z=row*42+6+floor(rand()*29);
    const r=Math.hypot(x+ox+768,z+oz+768);
    if (r<76||r>955) continue;
    const ore=Math.abs(z+oz+768)>753?['Ice','Oxite','Nitrice','Volatiles'][floor(rand()*4)]:ores[floor(rand()*ores.length)];
    const y=floor(top[z*width+x]-.5), points=[];
    if(density(x,y,z)<128) continue;
    for(let dz=-3;dz<=3;dz++) for(let dx=-3;dx<=3;dx++){
        if(dx*dx+dz*dz>6+rand()*4) continue;
        const dy=floor(top[(z+dz)*width+x+dx]-.5)-y;
        for(let d=0;d<3;d++){
            if(density(x+dx,y+dy-d,z+dz)<128) continue;
            points.push(127+dx,127+dy-d,127+dz);
        }
    }
    if(points.length>254*3||density(x,y,z)<128||density(x,y+1,z)>=128) throw Error('Invalid ore');
    patches.push('        (new Vector3Int('+[x+ox,y,z+oz].join(', ')+'), "'+veinId(ore)+'", "'+Buffer.from(points).toString('base64')+'"),');
}
tiles.push(tile);checksums.push(checksum);
if(process.argv.includes('--write')) writeFileSync(path,gzipSync(bytes,{level:6}));
const packed=readFileSync(path);
if(!gunzipSync(packed).equals(bytes)) throw Error('Unexpected terrain at '+tile);
if(tile===terrainTileIndex(1,1,layer)) for(let x=207;x<=305;x++) for(let z=207;z<=305;z++)
    if(density(x,sea+139,z)<128||density(x,sea+140,z)>=128) throw Error('Spawn grade');
size+=bytes.length;
compressed+=packed.length;
console.log({tile,checksum,bytes:bytes.length});
}
const source=['// Generated by tools/LunarTerrain.mjs.','using UnityEngine;','','namespace MillersTide;','',
    'internal static class TideLunarLayout','{','    internal static readonly int[] Tiles = { '+tiles.join(', ')+' };',
    '    internal static readonly int[] Checksums = { '+checksums.join(', ')+' };',
    '    internal static readonly (Vector3Int Root, string VeinId, string PackedOffsets)[] OrePatches =','    {',
    ...patches,'    };','}',''].join('\n');
if(process.argv.includes('--write')) {
    writeFileSync(layout,source);
}
if(readFileSync(layout,'utf8').replaceAll('\r','')!==source) throw Error('Lunar tile and runtime disagree');
if(!ores.every(name=>patches.some(p=>p.includes('"'+veinId(name)+'"')))) throw Error('Missing lunar seam');
console.log({tiles,size,compressed,seams:patches.length});
