import { readFileSync, writeFileSync } from 'node:fs';
import { createPng } from './GargantuaTexture.mjs';

// One equirectangular sky. Sample the same 3D field on both hemispheres
// so the dust lanes continue through the surface observer's horizon.
const dir = new URL('../Mod/GameData/Worlds/MillerTide/Textures/', import.meta.url);
const tau = Math.PI * 2;
const clamp = x => Math.min(1, Math.max(0, x));
const smooth = x => (x=clamp(x), x*x*(3-2*x));
const bell = x => Math.exp(-x*x);
let seed = 0x47415645;
const random = () => ((seed = (Math.imul(seed,1664525) + 1013904223) >>> 0) / 4294967296);
const lattice = Float32Array.from({length:128**3}, () => random()*2 - 1);
const mix = (a,b,f) => a + f*(b-a);
function noise(x,y,z) {
    const i=Math.floor(x), j=Math.floor(y), k=Math.floor(z);
    const a=i&127, b=(i+1)&127, c=(j&127)<<7, d=((j+1)&127)<<7, e=(k&127)<<14, f=((k+1)&127)<<14;
    const u=smooth(x-i), v=smooth(y-j);
    return mix(mix(mix(lattice[a+c+e],lattice[b+c+e],u),mix(lattice[a+d+e],lattice[b+d+e],u),v),
        mix(mix(lattice[a+c+f],lattice[b+c+f],u),mix(lattice[a+d+f],lattice[b+d+f],u),v),smooth(z-k));
}
function dust(x,y,z,n=7) {
    let v=0, weight=0.57;
    for(let i=0;i<n;i++) {
        v+=weight*noise(x,y,z);
        const temp=x;
        x=y*2.09+43; y=z*2.09+12; z=temp*2.09+8;
        weight*=0.60;
    }
    return v;
}
const width=4096, height=2048;
const sky=new Float32Array(width*height*3);
const latitude=(x,y,z)=>0.84*x+0.479*y-0.255*z;
function paintRow(j) {
    const elevation=(.5-(j+0.5)/height)*tau/2, y=Math.sin(elevation), cos=Math.cos(elevation);
    for (let i=0;i<width;i++){
        const angle=((i+0.5)/width-0.5)*tau, x=cos*Math.sin(angle), z=cos*Math.cos(angle);
        const p=latitude(x,y,z), core=bell((x+.017)/.55)*bell((y-.37)/.53)*clamp(z);
        const t=(j*width+i)*3;
        // The blue horizon haze belongs to the surface atmosphere, not space.
        let r=5, g=10, b=24;
        if (Math.abs(p)<0.82) {
            const field=dust(5*x,5*y,5*z,5), warp=dust(18*x+2,18*y,18*z);
            const clouds=dust(34*x+9,34*y,34*z), threads=dust(125*x,125*y,125*z,5);
            const lane=p+0.124*field+0.039*warp+0.017*clouds;
            const disk=bell(lane/(.135+.06*core)), veil=bell(p/.32);
            const ragged=clamp(.56+.75*clouds+.55*warp+threads*.45);
            const shadows=clamp(bell((lane-.033)/(.026+.038*ragged))*(.58+.73*warp+.63*threads)
                + .74*bell((lane+.068+warp*.035)/.021)*ragged);
            const glow=(.46+.54*core)*(.50+.70*ragged)*(.69+.42*field+.30*threads)*(1-.90*shadows);
            const light=glow*(disk+.27*veil)*(1+random()*.22);
            const blue=light*(.4+.57*clamp(.56+field+warp));
            const rose=disk*clamp(1.2*warp+.57*threads+.8*clouds-.46)*(.48+.52*core);
            const gold=light*core*(.7+.3*bell((lane+.065)/.09));
            r+=light*32+rose*90+gold*85+blue*7;
            g+=light*40+rose*15+gold*53+blue*19;
            b+=light*61+rose*44+gold*23+blue*46;
        }
        const grain=(random()-.5)*2.7;
        sky[t]+=r+grain;sky[t+1]+=g+grain;sky[t+2]+=b+grain;
    }
}
let placed=0;
function star(x,y,z,brightness){
    const px=width*(.5+Math.atan2(x,z)/tau)-.5, py=height*(.5-2*Math.asin(y)/tau)-.5;
    const aspect=1/Math.max(.03,Math.sqrt(1-y*y)), color=random();
    const tint=color<.12?[1,.76,.53]:color<.46?[.67,.83,1]:[.95,.97,1];
    const radius=.31+Math.min(brightness,1.8)*.39;
    const extent=brightness>1.3?14:brightness>.55?5:2;
    const amp=brightness;
    for(let j=Math.floor(py-extent);j<=py+extent;j++){
        if(j<0||j>=height)continue;
        for(let i=Math.floor(px-extent*aspect);i<=px+extent*aspect;i++){
            const u=(i-px)/aspect, v=j-py, q=u*u+v*v;
            let light=Math.exp(-q/(radius*radius))*1.38;
            if (brightness>.55)light+=.16*Math.exp(-q/5);
            if (brightness>1.3)light+=.044*Math.exp(-q/54)+.09*Math.exp(-q/17)*Math.exp(-Math.min(u*u,v*v)*6);
            const k=3*(j*width+(i+width)%width);
            for(let c=0;c<3;c++)sky[k+c]+=amp*255*light*tint[c];
        }
    }
    placed++;
}
function hemisphere(first, sign) {
    for (let j=first;j<first+height/2;j++) paintRow(j);
    // Bright foreground stars have a much wider distribution than the unresolved core.
    for(let k=0;k<165000;k++){
        const y=sign*random(), a=tau*random(), h=Math.sqrt(1-y*y),x=h*Math.sin(a),z=h*Math.cos(a);
        if(k<17500)star(x,y,z,.16+random()**3*.89+random()**60*1.6);
        else if(random()<bell(latitude(x,y,z)/.158))star(x,y,z,.09+random()**3*.57);
    }
}
// Preserve the original upper star positions and the moon's crater pattern.
hemisphere(0, 1);
const moonSeed=seed;
hemisphere(height/2, -1);
seed=moonSeed;
function save(name,data) {
    const url=new URL(name,dir);
    if(process.argv.includes('--verify')){
        if(!data.equals(readFileSync(url)))throw Error(name+' is stale');
    }else writeFileSync(url,data);
    console.log(name, data.length, 'bytes');
}
save('MidnightSky.png',createPng(width,height,(x,y,p)=>{
    const i=3*(x+y*width);
    for(let c=0;c<3;c++)p[c]=clamp(sky[i+c]/255);
    p[3]=1;
}));
console.log(placed,'stars');

// The moon's albedo stays fixed. The moving terminator is shaded on a sphere
// in TideNightSky, so waxing and waning retain the same crater landmarks.
const size=1024, disc=.62;
const scars=new Float32Array(size*size);
for(let k=0;k<4100;k++){
    const x=random()*size,y=random()*size;
    const radius=1.2+random()**5*(k<260?34:7);
    if((x-size/2)**2+(y-size/2)**2>(size*.34)**2)continue;
    for(let j=Math.max(0,Math.floor(y-1.5*radius));j<Math.min(size,y+1.5*radius);j++)
    for(let i=Math.max(0,Math.floor(x-1.5*radius));i<Math.min(size,x+1.5*radius);i++){
        const u=(i-x)/radius,v=(j-y)/radius,d=Math.sqrt(u*u+v*v);
        scars[i+j*size]+=.115*bell((d-1)/.12)-.085*bell(d/.91)+.12*bell((d-.76)/.21)*(.67*u+.74*v);
    }
}
const albedo=new Float32Array(size*size*4);
save('TideMoon.png',createPng(size,size,(x,y,p)=>{
    const u=(2*(x+.5)/size-1)/disc, v=(1-2*(y+.5)/size)/disc;
    const radius=Math.sqrt(u*u+v*v),z=Math.sqrt(Math.max(0,1-radius*radius));
    const edge=smooth((1-radius)*320+.5);
    const halo=clamp((.33*Math.exp(-10*Math.abs(radius-1))+.08*bell((radius-1)/.34))*smooth((1.57-radius)/.18));
    const idx=y*size+x;
    let light=0;
    if(edge>0) {
        const detail=dust(17*u,17*v,17*z,6), maria=dust(2.5*u+9,2.5*v+3,2.5*z,6);
        const dark=smooth(.24+1.9*maria+.32*detail);
        const fissures=bell((maria+.052*detail-.015)/.014);
        light=(.92-.34*dark+.15*detail+.055*fissures+scars[idx]+.06*(random()-.5))*(.74+.26*Math.pow(z,.45));
        for(const [a,b,s] of [[.26,-.51,1],[-.57,.18,.58],[-.15,.74,.47]]){
            const d=Math.hypot(u-a,v-b)/s, angle=Math.atan2(v-b,u-a);
            light+=.30*bell(d/.045)+.13*bell(d/.39)*Math.pow(Math.abs(Math.sin(angle*19+Math.cos(angle*15))),14);
        }
    }
    p[3]=edge+(1-edge)*halo;
    for(let c=0;c<3;c++){
        const surface=clamp(light*[.92,1.03,1.14][c]);
        p[c]=edge*surface+(1-edge)*halo*[.41,.66,1][c];
        albedo[idx*4+c]=p[c];
    }
    albedo[idx*4+3]=p[3];
}));
if(process.argv.includes('--preview')){
    // Perspective study. Render the same sky directions, moon UVs and phase
    // shading used by the surface meshes, without the game's moving clouds.
    const w=1560,h=780;
    const preview=createPng(w,h,(x,y,p)=>{
        const dx=(x-w*.5)/840, dy=(h*.5-y)/840;
        const tilt=.55, yaw=-.24;
        const up=Math.sin(tilt)+dy*Math.cos(tilt),flat=Math.cos(tilt)-dy*Math.sin(tilt);
        const X=Math.cos(yaw)*dx+Math.sin(yaw)*flat, Z=Math.cos(yaw)*flat-Math.sin(yaw)*dx;
        const ix=Math.floor(width*(.5+Math.atan2(X,Z)/tau))%width;
        const iy=Math.min(height-1,Math.floor(height*(.5-2*Math.asin(up/Math.hypot(dx,dy,1))/tau)));
        const moon=Math.atan2(.58*.97,.23+.60*.97), fwd=Z*Math.cos(moon)+up*Math.sin(moon);
        const u=X/fwd/.145, v=(up*Math.cos(moon)-Z*Math.sin(moon))/fwd/.145;
        const idx=(Math.floor((1-v)*size/2)*size+Math.floor((1+u)*size/2))*4;
        const on=Math.abs(u)<1&&Math.abs(v)<1;
        const lit=.68+.32*Math.sqrt(Math.max(0,1-(u*u+v*v)/(disc*disc)));
        for(let c=0;c<3;c++){
            const bg=clamp(sky[(iy*width+ix)*3+c]/255);
            p[c]=on?clamp(bg*(1-albedo[idx+3])+albedo[idx+c]*lit):bg;
        }
        p[3]=1;
    });
    writeFileSync(new URL('../dist/Midnight-preview.png',import.meta.url),preview);
    // Hold the direction and albedo fixed to compare all eight nights.
    const strip=createPng(1568,216,(x,y,p)=>{
        const phase=Math.floor(x/196),angle=phase*tau/8;
        const u=(x%196-97.5)/108, v=(107.5-y)/108;
        const z=Math.sqrt(Math.max(0,1-(u*u+v*v)/(disc*disc)));
        const dot=z*Math.cos(angle)-u/disc*Math.sin(angle);
        const lit=smooth((dot+.045)/.09), fraction=.5+.5*Math.cos(angle);
        const idx=(Math.floor((1-v)*size/2)*size+Math.floor((1+u)*size/2))*4;
        const on=u*u+v*v<=disc*disc;
        const alpha=albedo[idx+3]*(on?1:fraction);
        for(let c=0;c<3;c++){
            const bg=clamp(sky[((y+455)*width+x+1240)*3+c]/255);
            const shade=on?mix([.065,.093,.15][c],.68+.32*Math.max(0,dot),lit):1;
            p[c]=clamp(bg*(1-alpha)+albedo[idx+c]*shade*alpha);
        }
        p[3]=1;
    });
    writeFileSync(new URL('../dist/Moon-phases.png',import.meta.url),strip);
}
