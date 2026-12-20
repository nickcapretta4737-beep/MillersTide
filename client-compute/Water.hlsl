// Input and output textures use the same UV origin as Unity Texture2D.SetPixels32.
// Return straight-alpha sRGB. Unity's material supplies the day/night ocean tint,
// depth transparency, room clipping and the actual displaced surface.
cbuffer Parameters : register(b0)
{
    uint Width;
    uint Height;
    uint Mode;
    uint Quality;
    float4 Args[64];
};
RWStructuredBuffer<uint> Pixels : register(u0);

static const float TAU = 6.28318530718;
#define Time Args[0].x
#define Strength Args[0].y
#define Transmission Args[0].z
#define Night Args[0].w

// Value noise on a torus. Wrapping before hashing keeps the animated current and
// whitewater continuous when the mesh crosses the edge of a texture repeat.
float noiseTile(float2 uv, float2 period)
{
    float2 p = uv * period;
    float2 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    float4 grid = floor(p).xyxy + float4(0, 0, 1, 1);
    uint4 wrapped = (uint4)(grid - period.xyxy * floor(grid / period.xyxy));
    uint4 seed = wrapped.xxzz * 0x9e3779b9u + wrapped.ywyw * 0x85ebca6bu;
    seed ^= seed >> 16;
    seed *= 0x7feb352du;
    seed ^= seed >> 15;
    float4 values = (float4)(seed & 0x00ffffffu) / 16777215.0;
    float2 column = lerp(values.xy, values.zw, f.x);
    return lerp(column.x, column.y, f.y);
}

// Match TideOceanPattern's two long rolls, then add shorter intersecting
// capillary waves. The caller already integrates wind into the mesh UVs.
float4 slopes(float2 uv)
{
    float2 w = TAU * uv;
    float across = w.x - w.y;
    float bend = .47 * sin(across) + .17 * sin(2 * w.x - w.y + .71);
    float swell = w.x + 2 * w.y + bend;
    float back = w.x + 3 * w.y + .51 + .32 * sin(across + 1.10);
    float2 chop = float2(5 * w.x + 14 * w.y, 15 * w.x + 9 * w.y);
    chop += .89 * sin(float2(3 * w.x - 2 * w.y, 4 * w.x - 7 * w.y) + Time * float2(.45, -.74));
    chop += float2(-1.74, 1.33) * Time;
    float2 gradient = float2(.028, .056) * cos(swell) + float2(.003, .008) * cos(back);
    gradient += float2(.021, .062) * cos(chop.x) + float2(.049, .028) * cos(chop.y);
    if (Quality >= 2)
    {
        float2 fine = float2(31 * w.x - 14 * w.y, 12 * w.x + 39 * w.y) + .79 * sin(chop);
        gradient += .031 * cos(fine + float2(.92, -1.04) * Time);
    }
    return float4(Strength * gradient, sin(swell), .62 * sin(chop.x) + .38 * sin(chop.y));
}

float4 ocean(float2 uv)
{
    float4 s = slopes(uv);
    float disruption = noiseTile(uv + Time * float2(.011, -.006), float2(13, 9));
    float level = .43 + dot(s.xy, float2(1.1, 1.5)) + .069 * s.z + .062 * s.w;
    float3 water = lerp(float3(12, 40, 62), float3(47, 87, 114), saturate(level)) / 255;
    float peak = smoothstep(.68, 1, s.z) * smoothstep(.51, .98, s.w + .24 * (disruption - .5));
    float spindrift = peak * smoothstep(.75, 1, Strength) * (.09 + .39 * smoothstep(.4, .88, disruption));
    // Only small crests break away from shore. Specular highlights are local
    // to the eye and are evaluated once in the separate near field pass.
    return float4(lerp(water, float3(.71, .87, .93), spindrift), 1);
}

float foamLace(float a, float b)
{
    float filaments = 1 - smoothstep(.015, .175, abs(a + .38 * b - .68));
    return saturate(.16 + .46 * filaments + .38 * smoothstep(.24, .81, a * .61 + b * .39));
}

float4 breaker(float2 uv)
{
    // The UV below the face occupies exactly 64 of the original 256 texels.
    // Above it the curling lip lives near profile 10, with the summit at 12.
    float surf = (uv.y * 256 - 64.5) / 64;
    float row = max(0, surf) * (64.0 * 21.0 / 191.0);
    float u = uv.x;
    float roll = noiseTile(float2(u, .032 * Time), float2(9, 4));
    float swell = noiseTile(float2(u + .007 * row, .031 * row - .014 * Time), float2(17, 13));
    float curl = 10.1 + 1.48 * (roll - .5) + .88 * (swell - .5);
    float fall = curl - row;
    float2 drift = float2(u + .015 * swell + .009 * sin(.58 * row + TAU * roll), .036 * row + .029 * Time);
    float sheet = noiseTile(drift, float2(63, 9));
    float swirl = noiseTile(drift + .014 * sheet, float2(154, 36));
    float highlight = 1 - smoothstep(.025, .31, abs(sheet + .12 * swirl - .57));
    float lip = smoothstep(4.2, 9.4, row) * (1 - smoothstep(10, 14, row));
    float3 water = lerp(float3(.055, .15, .245), float3(.014, .044, .119), smoothstep(0, 3.5, row));
    water += lip * float3(.061, .186, .26) * (.76 + .52 * highlight);
    water += smoothstep(10, 16, row) * float3(.023, .062, .099);
    water *= .64 + .37 * swell + .26 * sheet + .21 * swirl;
    // Material moves up the wall, curls over at the crown, then falls in
    // broken fingers. Positive texture Y advection on the front is downward.
    float2 rollUv = float2(u + .007 * fall * roll + .008 * sheet,
                          .092 * row + .11 * Time + .024 * sin(TAU * roll + Time));
    float bubbles = noiseTile(rollUv, float2(87, 9));
    float flakes = noiseTile(rollUv + .005 * bubbles, float2(237, 27));
    float cap = 1 - smoothstep(.16, .64 + .95 * roll, abs(fall + .34 * (bubbles - .5)));
    float runoff = smoothstep(.55, .88, sheet + .15 * swirl) * smoothstep(5.4, 9.7, row);
    float back = smoothstep(.17, 1.7, -fall) * (1 - smoothstep(12.4, 15.9, row));
    float froth = max(cap, max(.66 * runoff * lip, .56 * back * smoothstep(.45, .83, swirl)));
    froth *= foamLace(bubbles, flakes);
    if (surf < .45)
    {
        float2 flow = float2(u + .009 * roll, surf - .18 * Time);
        float reach = surf + .36 * (noiseTile(flow, float2(19, 2)) - .5);
        float bow = smoothstep(-.95, -.53, reach) * (1 - smoothstep(-.23, .23, reach));
        float boil = noiseTile(flow + .006 * swell, float2(106, 6));
        float fleck = noiseTile(flow + .003 * boil, float2(263, 15));
        froth += bow * foamLace(boil, fleck);
    }
    float3 foam = float3(.93, .98, 1) * (.74 + .17 * flakes + .09 * highlight);
    float3 color = lerp(water, foam, saturate(froth));
    color *= lerp(1, float3(.35, .45, .61), Night);
    return float4(color, 1);
}

float4 shore(float2 uv)
{
    // U is the actual shore-normal phase from TideSurfProfile. The incoming
    // face, top and receding sheet stay locked to the animated surf mesh.
    float2 drift = uv + Time * float2(-.041, .009);
    float wobble = noiseTile(drift, float2(4, 13));
    float phase = frac(uv.x + .5 + .039 * (wobble - .5)) - .5;
    float bubble = noiseTile(drift + .012 * wobble, float2(21, 32));
    float fleck = noiseTile(drift + .009 * bubble, float2(37, 53));
    float cap = 1 - smoothstep(.011, .054, abs(phase - .005));
    float face = smoothstep(-.14, -.036, phase) * (1 - smoothstep(-.025, .014, phase));
    float wash = smoothstep(.023, .064, phase) * (1 - smoothstep(.12, .39, phase));
    float foam = .96 * cap + .69 * wash * foamLace(bubble, fleck);
    float opacity = saturate(foam + .53 * face);
    float3 tint = lerp(float3(.16, .49, .58), float3(.89, .96, .98), foam / max(.001, opacity));
    return float4(tint, opacity);
}

// Integrate each light lobe in the reflected view. A flattened disc matches
// Gargantua's oblique accretion band. The centre remains dark.
float3 highlights(float3 ray, float glimmer)
{
    float3 sun = Args[1].xyz;
    float3 moon = Args[2].xyz;
    float3 diskUp = Args[6].xyz;
    float facing = dot(ray, sun);
    float dist = max(0, 2 - 2 * facing);
    float diskY = dot(ray, diskUp);
    float rim = 1 - smoothstep(.001, .007, abs(dist - .007));
    float band = (1 - smoothstep(.003, .032, abs(diskY))) * (1 - smoothstep(.025, .085, dist));
    float light = (.51 * rim + .72 * band) * smoothstep(.001, .006, dist) + .11 * exp2(-19 * dist);
    float lunar = exp2(-160 * max(0, 1 - dot(ray, moon)));
    float bolt = exp2(-24 * max(0, 1 - dot(ray, Args[3].xyz)));
    float3 lit = float3(1, .63, .34) * (light * Args[1].w);
    lit += float3(.54, .78, 1) * (.74 * lunar * Args[2].w);
    lit += float3(.77, .87, 1) * ((.73 * bolt + .026) * Args[3].w);
    // The real star panorama is already reflected through the near mesh.
    // Modulate its pinpricks with independent, smaller surface ripples.
    lit += float3(.38, .62, 1) * (.068 * Args[5].z * glimmer);
    return lit * (.84 + .16 * glimmer);
}

float4 surface(float2 uv)
{
    float2 p = (uv - .5) * Args[4].w;
    float r2 = dot(p, p);
    float fade = 1 - smoothstep(.13, .245, dot(uv - .5, uv - .5));
    if (fade <= 0) return 0;
    float2 phase = p / 28 + Args[4].xy;
    float4 slope = slopes(phase);
    float3 toSurface = float3(p.x, -max(.05, Args[4].z - .11 * slope.z), p.y);
    float3 normal = normalize(float3(-slope.x, 1, -slope.y));
    float3 ray = reflect(normalize(toSurface), normal);
    float glimmer = smoothstep(.68, 1, slope.w);
    float3 emission = 0;
    if (Args[5].x > 0)
        emission = highlights(ray, glimmer) * Args[5].x * smoothstep(-.14, .016, ray.y);
    if (Args[5].y > 0)
    {
        float wake = 0;
        [unroll] for (int i = 0; i < 4; ++i)
        {
            float4 pulse = Args[7 + i];
            float2 d = pulse.xy - p;
            float radius = .17 + .69 * pulse.z;
            float range = dot(d, d);
            float ring = abs(range - radius * radius);
            float glow = .36 * exp2(-2.1 * range) + .75 * exp2(-4.8 * ring);
            wake += pulse.w * glow;
        }
        float grain = noiseTile(phase - Time * .006, float2(76, 53));
        float plankton = .17 * smoothstep(.48, .92, slope.z) * glimmer * Args[5].w;
        float churn = (plankton + saturate(wake) * (.25 + .52 * grain)) * Args[5].y;
        emission += float3(.038, .99, .84) * churn;
    }
    // Straight alpha keeps the existing depth tint, coast and geometry visible.
    float alpha = max(emission.r, max(emission.g, emission.b));
    return float4(emission / max(.003, alpha), saturate(alpha) * fade);
}

[numthreads(8,8,1)]
void Shade(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= Width || id.y >= Height) return;
    float2 uv = (id.xy + .5) / float2(Width, Height);
    float4 color = 0;
    [branch] if (Mode == 10) color = ocean(uv);
    else if (Mode == 11) color = breaker(uv);
    else if (Mode == 12) color = surface(uv);
    else if (Mode == 13) color = shore(uv);
    uint4 rgba = (uint4)round(saturate(color) * 255);
    Pixels[id.y * Width + id.x] = rgba.x | (rgba.y << 8) | (rgba.z << 16) | (rgba.w << 24);
}
