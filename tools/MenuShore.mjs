// Render the menu's seamless stereo shoreline offline. No runtime synthesis.
// node tools/MenuShore.mjs obj/MenuShore.wav
// ffmpeg -i obj/MenuShore.wav -c:a libvorbis -q:a 5 Mod/GameData/Worlds/MillerTide/Audio/MenuShore.ogg
import { writeFileSync } from 'node:fs';

const rate = 24000, seconds = 72, frames = seconds * rate;
const tau = 2 * Math.PI;
const audio = [new Float32Array(frames), new Float32Array(frames)];
let seed = 0x13ce78a3;
function random() {
    seed ^= seed << 13;
    seed ^= seed >>> 17;
    seed ^= seed << 5;
    return (seed >>> 0) / 4294967296;
}

// Run each filter around the whole circle once before retaining any samples.
function lowpass(input, cutoff) {
    const out = new Float32Array(frames);
    const k = 1 - Math.exp(-tau * cutoff / rate);
    let value = 0;
    for (let pass = 0; pass < 2; pass++)
        for (let i = 0; i < frames; i++)
            out[i] = value += k * (input[i] - value);
    return out;
}

function band(lo, hi) {
    const noise = new Float32Array(frames);
    for (let i = 0; i < frames; i++) noise[i] = random() - 0.5;
    const top = lowpass(lowpass(noise, hi), hi);
    const bottom = lowpass(lowpass(top, lo), lo);
    let energy = 0;
    for (let i = 0; i < frames; i++) {
        const v = top[i] -= bottom[i];
        energy += v * v;
    }
    const gain = Math.sqrt(frames / energy);
    for (let i = 0; i < frames; i++) top[i] *= gain;
    return top;
}

// Time, strength, width and lateral travel. The wrap from the last to
// the first wave is also a long, quiet stretch.
const waves = [
    [5.8, 0.84, 1.04, 0.34], [17.0, 0.68, 0.86, -0.20],
    [30.4, 1.00, 1.15, -0.40], [40.8, 0.71, 0.94, 0.25],
    [53.5, 0.88, 1.07, 0.18], [64.1, 0.74, 0.88, -0.26]
];
function crest(time, rise, fall) {
    const x = time / (time < 0 ? rise : fall);
    return Math.exp(-0.5 * x * x);
}

// Lapping water and tiny bubbles left behind by the receding foam.
const laps = [];
for (let t = 0.7; t < seconds; t += 1.3 + random() * 2.2) {
    const pan = random() * 1.6 - 0.8;
    const strength = 0.36 + random() * 0.64;
    laps.push([t, pan, strength]);
    for (let b = 0; b < 75; b++) {
        const start = Math.floor((t + random() ** 2 * 1.3) * rate);
        const pitch = 460 + 2700 * random() ** 2;
        const decay = 0.004 + 0.011 * random();
        const gain = strength * (0.004 + 0.044 * random() ** 3);
        for (let j = 0; j < 6 * decay * rate; j++) {
            const s = j / rate;
            const v = gain * Math.exp(-s / decay) * Math.sin(tau * pitch * s * (1 + 2.3 * s));
            audio[0][(start + j) % frames] += v * (1 - pan);
            audio[1][(start + j) % frames] += v * (1 + pan);
        }
    }
}

// Each layer shares its low frequencies across the stereo field. The foam
// spreads wider and arrives a little later than the rolling body of the wave.
const step = rate / 200;
function layer(lo, hi, width, envelope) {
    const center = band(lo, hi);
    for (let ch = 0; ch < 2; ch++) {
        const side = band(lo, hi);
        const mono = Math.sqrt(1 - width * width);
        let gain = envelope(0, ch);
        for (let i = 0; i < frames; i += step) {
            const next = envelope(((i + step) % frames) / rate, ch);
            for (let j = 0; j < step; j++) {
                const mix = center[i + j] * mono + side[i + j] * width;
                audio[ch][i + j] += mix * (gain + (next - gain) * j / step);
            }
            gain = next;
        }
    }
}
function breakers(t, ch, delay, rise, fall) {
    let value = 0;
    for (const [at, strength, width, drift] of waves) {
        const age = (t - at - delay - (ch - 0.5) * drift + seconds * 1.5) % seconds - seconds / 2;
        value += strength * crest(age / width, rise, fall);
    }
    return value;
}
const swell = (t, cycles, phase = 0) => Math.sin(tau * cycles * t / seconds + phase);
layer(52, 230, 0.24, (t, ch) =>
    0.045 + 0.009 * swell(t, 5) + 0.006 * swell(t, 13) + 0.085 * breakers(t, ch, -0.38, 1.35, 1.45));
layer(170, 940, 0.58, (t, ch) =>
    0.034 + 0.009 * swell(t, 9, ch) + 0.127 * breakers(t, ch, 0, 0.38, 1.12));
layer(650, 3300, 0.81, (t, ch) =>
    0.013 + 0.004 * swell(t, 21, ch) + 0.105 * breakers(t, ch, 0.39, 0.36, 1.49) +
    0.031 * breakers(t, ch, 3.65, 0.75, 1.1));
layer(1450, 5400, 0.95, (t, ch) => {
    let edge = 0.005 + 0.032 * breakers(t, ch, 0.85, 0.52, 1.68);
    for (const [at, pan, strength] of laps) {
        const age = (t - at + 1.5 * seconds) % seconds - seconds / 2;
        edge += 0.025 * strength * (1 + (2 * ch - 1) * pan) * crest(age, 0.19, 0.58);
    }
    return edge * (1 + 0.13 * swell(t, 89, ch) + 0.08 * swell(t, 227, ch));
});

const pcm = Buffer.alloc(44 + 4 * frames);
pcm.write('RIFF');
pcm.writeUInt32LE(pcm.length - 8, 4);
pcm.write('WAVEfmt ', 8);
pcm.writeUInt32LE(16, 16);
pcm.writeUInt16LE(1, 20);
pcm.writeUInt16LE(2, 22);
pcm.writeUInt32LE(rate, 24);
pcm.writeUInt32LE(rate * 4, 28);
pcm.writeUInt16LE(4, 32);
pcm.writeUInt16LE(16, 34);
pcm.write('data', 36);
pcm.writeUInt32LE(frames * 4, 40);
for (let i = 0; i < frames; i++)
    for (let ch = 0; ch < 2; ch++)
        pcm.writeInt16LE(Math.round(32767 * Math.tanh(audio[ch][i])), 44 + 4 * i + 2 * ch);
writeFileSync(process.argv[2], pcm);
