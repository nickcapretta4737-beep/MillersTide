// One record per four uints, including a capture time and origin in record 0.
// Every dispatched slot is written even when culled. No counters, sorting,
// prior frame state or scene geometry are shared across the device boundary.
cbuffer Parameters : register(b0)
{
    uint Width;
    uint Height;
    uint Mode;
    uint Quality;
    float4 Args[64];
};
RWStructuredBuffer<uint> Pixels : register(u0);

// 0 camera xyz, time. 1-3 view axes with vertical/horizontal half tangents.
// 4 sunlight, daylight. 5 rain, bubbles, spray, local water surface.
// 6 wave front, travel sign, height, speed. 7 lightning xyz and age.
// 8 lightning normal and seed. 9 wind xz and sea datum.
// 16-63 pairs of tested rain columns or up to 48 fixed asteroid bounds.
#define Eye Args[0].xyz
#define Clock Args[0].w
#define Day Args[4].w

uint Mix(uint v)
{
    v = (v ^ (v >> 16)) * 0x7feb352du;
    v = (v ^ (v >> 15)) * 0x846ca68bu;
    return v ^ (v >> 16);
}
float Sample01(uint v) { return (Mix(v) >> 8) / 16777215.; }

bool Visible(float3 ray, float pad)
{
    // Pad for camera motion between updates. The renderer still depth-tests
    // against terrain, buildings and ships using the current Unity camera.
    float z = dot(ray, Args[1].xyz);
    return z > -pad && abs(dot(ray, Args[2].xyz)) < z * Args[2].w + pad
                    && abs(dot(ray, Args[3].xyz)) < z * Args[1].w + pad;
}

// Position is fixed point relative to the capture origin. Data means
// metres per second for moving effects or a fixed long axis for shards.
uint4 Mark(uint style, float3 world, float3 data, float size, float3 tint, float alpha)
{
    float3 ray = world - Eye;
    float unit = style == 4 ? 16. : style == 2 ? 64. : 1024.;
    if (alpha < .012 || any(abs(ray) * unit > 32767.) ||
        !Visible(ray, max(1., length(ray) * .16))) return 0;
    uint3 p = asuint(int3(round(ray * unit))) & 65535u;
    uint radius = (uint)clamp(round(size * (unit * 8.)), 1., 8191.);
    uint3 v = asuint(int3(round(clamp(data * 8., -511., 511.)))) & 1023u;
    uint4 rgba = (uint4)round(saturate(float4(tint, alpha)) * 255.);
    return uint4(p.x | (p.y << 16), p.z | (radius << 16) | (style << 29),
        v.x | (v.y << 10) | (v.z << 20), rgba.x | (rgba.y << 8) | (rgba.z << 16) | (rgba.w << 24));
}

uint4 Rain(uint i, float4 noise)
{
    // Additional beads share the CPU emitter's raycasts, including roof
    // heights and waterline. Never carry a streak through the impact plane.
    uint slot = 16 + 2 * (i % 24);
    float4 column = Args[slot];
    float2 stop = Args[slot + 1].xy;
    float age = Clock - column.w;
    if (stop.y < .5 || age < 0. || age > 1.94 || i >= 24 * (4 + Quality * 4)) return 0;
    float3 p = column.xyz;
    float speed = 15. + 4. * noise.z;
    p.xz += (noise.xy - .5) * .55;
    p.y += (noise.w - .5) * 6. - speed * age;
    float alpha = smoothstep(0., .08, age) * (1. - smoothstep(1.55, 1.94, age));
    alpha *= smoothstep(.4, 1.4, p.y - stop.x) * smoothstep(.65, 2., distance(p, Eye));
    return Mark(0, p, float3(0., -speed, 0.), .007 + .010 * noise.w,
        lerp(float3(.53,.66,.85), float3(.86,.95,1.), Day), alpha * (.33 + .27 * noise.x));
}

uint4 Bubbles(uint i, float4 noise)
{
    // A small toroidal volume, anchored in world coordinates. Individual
    // bubbles rise at different speeds and wind around their vertical paths.
    float speed = .22 + .56 * noise.w;
    float phase = Clock * 2.4 + 6.283 * noise.y;
    float s, c;
    sincos(phase, s, c);
    float3 drift = float3(.055 * s, speed * Clock, .055 * c);
    float3 offset = (frac(noise.xyz + (drift - Eye) / 11. + .5) - .5) * 11.;
    float3 p = Eye + offset;
    float distanceFade = smoothstep(.38, 1.3, length(offset)) * (1. - smoothstep(3., 5.5, length(offset)));
    float surfaceFade = smoothstep(.06, .36, Args[5].w - p.y);
    float radius = .005 + .025 * noise.w * noise.w;
    float3 tint = lerp(float3(.36,.72,.81), float3(.88,1.,1.), Day);
    return Mark(1, p, float3(.132*c, speed, -.132*s), radius, tint, .75 * distanceFade * surfaceFade);
}

// Same signed lateral hash and crest profile as TideWaveLook.GetColumn.
float Swell(float x, uint salt)
{
    int left = (int)floor(x);
    float a = Sample01(asuint(left) * 0x9e3779b9u ^ salt);
    float b = Sample01(asuint(left + 1) * 0x9e3779b9u ^ salt);
    return lerp(a, b, smoothstep(0., 1., frac(x)));
}

uint4 Spray(uint i, float4 noise)
{
    float4 wave = Args[6];
    float z = Eye.z + (frac(noise.x - Eye.z / 320. + .5) - .5) * 320.;
    float lateral = -wave.y * z;
    float age = frac(Clock * .76 + noise.y);
    float pitch = 4. * age * (1. - age);
    float wind = clamp(Args[9].y * .24, -5., 5.);
    float3 p = float3((wave.x + 16. + 13. * age) * wave.y, Args[9].z, z + age * wind);
    float rise = 3. + 8. * noise.w;
    if (noise.z < .65)
    {
        float height = min(1., .82 + .11 * Swell(lateral / 285., 19)
            + .065 * Swell(lateral / 127., 73) + .025 * Swell(lateral / 69., 101));
        p.y += wave.z * height * .948;
        p.x += wave.y * 5.04 * (Swell(lateral / 102., 61) - .5);
    }
    p.y += pitch * rise;
    float3 v = float3(wave.y * (wave.w + 13. * .76), rise * (1. - 2. * age) * 3.04, wind * .76);
    float alpha = pitch * (1. - smoothstep(100., 160., abs(z - Eye.z)));
    alpha *= 1. - smoothstep(230., 350., distance(p, Eye));
    return Mark(2, p, v, .16 + .74 * noise.w, lerp(float3(.35,.51,.66), float3(.9,.98,1.), Day), .76 * alpha);
}

uint4 Sparks(uint i, float4 noise)
{
    float age = Args[7].w - .085 * noise.x;
    if (i >= 48 + 32 * Quality || age < 0.) return 0;
    float s, c;
    sincos(6.283 * noise.y, s, c);
    float3 v = float3(s, noise.z - .4, c) * (2. + 10. * noise.w) + Args[8].xyz * 7.;
    v -= Args[8].xyz * min(0., dot(v, Args[8].xyz));
    float3 p = Args[7].xyz + v * age;
    p.y -= 7. * age * age;
    v.y -= 14. * age;
    float burn = saturate(1. - age / (.28 + noise.z * .93));
    return Mark(3, p, v, .019 + .027 * noise.z, lerp(float3(1.,.32,.06), float3(1.,.98,.82), burn), burn);
}

uint4 Shale(uint i, float4 noise)
{
    // Static visual rubble only. Skip whole clusters outside the view or
    // beyond useful detail range before evaluating each facet's position.
    float4 field = Args[16 + i % 48];
    float3 toRock = field.xyz - Eye;
    float range = length(toRock);
    if (field.w <= 0. || range > 1350. || !Visible(toRock, field.w * 2. + .16 * range)) return 0;
    float s, c;
    sincos(6.283185 * noise.x, s, c);
    float height = 2. * noise.y - 1.;
    float width = sqrt(saturate(1. - height * height));
    float3 n = float3(c * width, height, s * width);
    float3 p = field.xyz + n * field.w * (1.02 + .48 * noise.z * noise.z);
    float dist = distance(p, Eye);
    // Ease out well before reaching the playable, editable voxel surface.
    float fade = smoothstep(45., 105., dist) * (1. - smoothstep(830., 1300., dist));
    float illumination = .13 + .87 * saturate(dot(n, Args[4].xyz) * .65 + .45);
    float3 rock = lerp(float3(.59,.56,.50), float3(.88,.91,.99), noise.z);
    return Mark(4, p, n * 32., .36 + 1.14 * noise.w, rock * illumination, fade * .92);
}

uint4 Particle(uint i)
{
    uint seed = i * 0x9e3779b9u + 553;
    float4 noise = float4(Sample01(seed), Sample01(seed + 1), Sample01(seed + 2), Sample01(seed + 3));
    uint mask = (Args[5].x > .5 ? 1 : 0) | (Args[5].y > .5 ? 2 : 0)
              | (Args[5].z > .5 ? 4 : 0) | (Args[7].w >= 0. && Args[7].w < 1.3 && dot(Args[8].xyz, Args[8].xyz) > .5 ? 8 : 0);
    uint active = max(1u, countbits(mask));
    uint ordinal = i % active;
    uint rank = i / active;
    uint4 result = 0;
    if (Mode == 31) result = Shale(i, noise);
    else if ((mask & 1) && ordinal == 0) result = Rain(rank, noise);
    else if ((mask & 2) && ordinal == countbits(mask & 1u)) result = Bubbles(rank, noise);
    else if ((mask & 4) && ordinal == countbits(mask & 3u)) result = Spray(rank, noise);
    else if (mask & 8)
    {
        noise.xy = frac(noise.xy + Args[8].w);
        result = Sparks(rank, noise);
    }
    return result;
}

[numthreads(8,8,1)]
void Shade(uint3 id : SV_DispatchThreadID)
{
    // Each invocation emits four packed words. Guard the padded final group.
    uint i = id.x + id.y * Width;
    uint slot = i * 4;
    if (id.x >= Width || id.y >= Height || slot + 3 >= Width * Height) return;
    uint4 data = i == 0 ? asuint(Args[0].wxyz) : Particle(i - 1);
    Pixels[slot] = data.x;
    Pixels[slot + 1] = data.y;
    Pixels[slot + 2] = data.z;
    Pixels[slot + 3] = data.w;
}
