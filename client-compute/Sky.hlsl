// World-space rays and directional-light cookies share a moving cloud field.
// All lengths in metres. Sky and shaft textures are sRGB with straight alpha.
cbuffer Parameters : register(b0)
{
    uint Width;
    uint Height;
    uint Mode;
    uint Quality;
    float4 Args[64];
};
RWStructuredBuffer<uint> Pixels : register(u0);

#define Sun       Args[0].xyz
#define Seconds   Args[0].w
#define Eye       Args[1].xyz
#define Flight    Args[1].w
#define Travel    Args[2].xy
#define Storm     Args[2].z
#define Gale      Args[2].w
#define Deck      Args[3].x
#define Reach     Args[3].y
#define Moon      Args[3].z
#define Air       Args[3].w
#define Dusk      Args[4].rgb
#define Twilight  Args[4].w
#define Lightning Args[5]
#define LightPos  Args[6].xyz
#define Span      Args[6].w
#define RightAxis Args[7].xyz
#define Depth     Args[7].w
#define UpAxis    Args[8].xyz
#define Day       Args[8].w

float3 SkyRay(float2 uv)
{
    float az = 6.28318531 * uv.x;
    float el = 3.14159265 * (uv.y - 0.5);
    return float3(cos(el) * cos(az), sin(el), cos(el) * sin(az));
}

// Four adjacent corners at once. The horizontal period must exactly match
// the wind offset wrap in TideSkyClouds on both sides of each tile.
float4 Hash4(uint4 v)
{
    v ^= v >> 16;
    v *= 0x7feb352du;
    v ^= v >> 15;
    return (v & 0x00ffffffu) * (1.0 / 16777216.0);
}

float Noise(float3 p, uint period)
{
    int3 cell = (int3)floor(p);
    float3 t = frac(p);
    t = t * t * (3 - 2 * t);
    uint2 x = (uint2)(cell.x + int2(0, 1)) & (period - 1u);
    uint2 z = (uint2)(cell.z + int2(0, 1)) & (period - 1u);
    uint4 baseHash = x.xyxy * 73856093u + z.xxyy * 19349663u + asuint(cell.y) * 83492791u;
    float4 h = lerp(Hash4(baseHash), Hash4(baseHash + 83492791u), t.y);
    float2 row = lerp(h.xz, h.yw, t.x);
    return lerp(row.x, row.y, t.z);
}

float Thickness() { return 104.0 + 35.0 * Storm + 20.0 * Gale; }

float Density(float3 world, bool fine)
{
    float h = (world.y - Deck) / Thickness() + 0.5;
    if (h <= 0.0 || h >= 1.0) return 0;
    float3 p = float3((world.x - Travel.x) / 350.0, h, (world.z - Travel.y) / 350.0);
    // Wide, relatively flat cloud bases with rounded, broken tops.
    float body = Noise(p * float3(1, 0.54, 1) + 4.27, 8u);
    float detail = Noise(p * float3(4, 1.33, 4) + 1.37, 32u);
    float field = body * 0.69 + detail * 0.31;
    if (fine)
        field += 0.15 * (Noise(p * float3(16, 5, 16) + 0.83, 128u) - 0.5);
    float wall = 0.38 * (1 - smoothstep(0, 0.24, h)) + 0.39 * h * h;
    return smoothstep(0.422, 0.654, field - wall + 0.186 * Storm + 0.075 * Gale)
        * smoothstep(0, 0.14, h) * (1 - smoothstep(0.74, 1, h));
}

float4 Volume(float3 ray)
{
    // Intersect the camera ray with the entire bank, including when the
    // camera is climbing through the layer or looking down on the tops.
    float mid = Deck - Eye.y;
    float halfHeight = Thickness() * 0.5;
    float dy = abs(ray.y) < 0.0001 ? 0.0001 : ray.y;
    float2 interval = (mid + float2(-halfHeight, halfHeight)) / dy;
    float begin = max(0, min(interval.x, interval.y));
    float end = min(Reach, max(interval.x, interval.y));
    if (begin >= end) return 0;
    // Limit shallow rays so a single step never jumps across an entire bank.
    uint steps = Quality == 1 ? 6u : (Quality == 2 ? 10u : 16u);
    float ds = min((end - begin) / steps, 78.0);
    float3 stepVector = ds * ray;
    float3 pos = Eye + (begin + ds * 0.5) * ray;
    float tau = 1;
    float3 integrated = 0;
    float facing = saturate(dot(ray, Sun));
    float rim = facing * facing;
    rim *= rim; rim *= rim; rim *= rim;
    float3 diffuse = lerp(float3(0.095, 0.14, 0.225) + Moon * float3(0.09, 0.14, 0.19),
                          float3(0.57, 0.67, 0.78), Day);
    diffuse *= 1 - Storm * 0.24 - Gale * 0.34;
    float3 direct = lerp(float3(1, 0.97, 0.91), Dusk, Twilight)
        * (Day * 0.52 + Twilight * (0.31 + facing * 0.23)) * (1 - Storm * 0.45 - Gale * 0.37);
    [loop] for (uint i = 0; i < steps && tau > 0.022; ++i)
    {
        float density = Density(pos, Quality >= 2);
        if (density > 0.001)
        {
            float height = saturate((pos.y - Deck) / Thickness() + 0.5);
            float occlusion = Density(pos + Sun * 43, false);
            if (Quality >= 3) occlusion += 0.52 * Density(pos + Sun * 91, false);
            float lit = exp2(-2.45 * occlusion) * (0.77 + 0.45 * rim);
            float3 color = diffuse * (0.79 + 0.36 * height) + direct * lit;
            float2 bolt = pos.xz - Eye.xz - Lightning.xz;
            color += float3(0.74, 0.82, 0.98) * Lightning.w * exp2(-dot(bolt, bolt) * 0.000021);
            float opacity = 1 - exp2(-density * ds * 0.061);
            integrated += color * (tau * opacity);
            tau *= 1 - opacity;
        }
        pos += stepVector;
    }
    float alpha = 1 - tau;
    float fade = 1 - smoothstep(Reach * 0.60, Reach, begin);
    return float4(integrated / max(0.0001, alpha), alpha * Flight * fade * (0.88 + 0.10 * Storm));
}

float4 Scatter(float3 ray)
{
    // Curved optical horizon depresses on ascent. Approximate single
    // scattering along the column with separate molecular and aerosol lobes.
    float h = ray.y + 0.19 * (1 - Air);
    float mu = clamp(dot(ray, Sun), -1.0, 1.0);
    float column = Air * rsqrt(0.012 + h * h);
    float rayleigh = 0.75 * (1 + mu * mu);
    const float g = 0.73;
    float m = rsqrt(1 + g * g - 2 * g * mu);
    float mie = (1 - g * g) * m * m * m;
    float3 scattered = 1 - exp(-float3(0.090, 0.20, 0.43) * column * rayleigh);
    float low = exp2(-5 * abs(h));
    float strength = saturate(0.22 + 0.27 * low + 0.025 * mie);
    float3 tint = sqrt(saturate(scattered + (0.038 * mie + low * 0.13) * float3(1, 0.92, 0.78)));
    float warmth = Twilight * saturate((0.36 + 0.59 * saturate(mu) + 0.04 * mie) * (0.24 + low));
    tint = lerp(float3(0.05, 0.09, 0.19), tint, Day);
    tint = lerp(tint, Dusk, warmth);
    float opacity = (Day * strength + (1 - Day) * low * 0.145 + warmth * 0.68)
        * (1 - Storm * 0.53 - Gale * 0.15) * smoothstep(-0.048, -0.002, h);
    return float4(tint, opacity * Air);
}

float4 Shadow(float3 origin, float fade)
{
    float3 dir = Sun / max(Sun.y, 0.04);
    uint count = Quality == 1 ? 4u : (Quality == 2 ? 6u : 9u);
    float ds = Thickness() / count;
    float3 start = origin + dir * (Deck - origin.y - 0.5 * Thickness() + 0.5 * ds);
    float density = 0;
    [loop] for (uint i = 0; i < count; ++i)
        density += Density(start + dir * (ds * i), false);
    float block = 1 - exp2(-density * ds * 0.061 / max(0.14, Sun.y));
    float opacity = fade * Flight * smoothstep(0.04, 0.19, Sun.y) * block * 0.68;
    return float4(1, 1, 1, 1 - opacity);
}

// Light focusing from the Hessian of a choppy superposition of waves.
// A near-singular projected area produces the bright moving filaments.
float Caustic(float2 p)
{
    float4 a = sin(float4(dot(p, float2(2.38, 0.73)), dot(p, float2(-0.69, 3.62)),
                         dot(p, float2(3.99, 4.18)), dot(p, float2(5.21, -2.55)))
                  + Seconds * float4(1.57, -1.22, 1.94, 2.29));
    float xx = dot(a, float4(0.86, 0.034, 0.31, 0.29));
    float xy = dot(a, float4(0.264, -0.177, 0.325, -0.142));
    float yy = dot(a, float4(0.081, 0.928, 0.34, 0.069));
    float area = abs((1 + xx) * (1 + yy) - xy * xy);
    return 1 / (1 + 12 * area * area);
}

float4 WaterCookie(float3 origin, float fade)
{
    float2 surface = origin.xz + Sun.xz * ((Eye.y + Depth - origin.y) / max(Sun.y, 0.06));
    float pattern = Caustic(surface);
    return float4(1, 1, 1, 1 - fade * Args[9].x * (1 - pattern) * 0.54);
}

float4 Shafts(float3 ray)
{
    // Snell refraction at the surface. Back-project successive samples on
    // each view ray to the ripples that concentrated the incident sunlight.
    float2 horizontal = 0.75 * Sun.xz;
    float3 refracted = float3(horizontal.x, sqrt(saturate(1 - dot(horizontal, horizontal))), horizontal.y);
    float reach = min(4.6, Depth / max(0.001, ray.y));
    uint count = Quality == 1 ? 4u : (Quality == 2 ? 6u : 9u);
    float sum = 0;
    [loop] for (uint i = 0; i < count; ++i)
    {
        float dist = (i + 0.5) * reach / count;
        float depth = max(0, Depth - ray.y * dist);
        float2 surface = Eye.xz + ray.xz * dist + horizontal * (depth / refracted.y);
        sum += Caustic(surface) * exp2(-0.12 * dist - 0.045 * depth);
    }
    float forward = saturate(dot(ray, refracted));
    float opacity = sum * (reach / count) * (0.12 + 0.29 * forward * forward);
    return float4(0.63, 0.96, 1, min(0.38, opacity));
}

[numthreads(8,8,1)]
void Shade(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= Width || id.y >= Height) return;
    float2 uv = (id.xy + 0.5) / float2(Width, Height);
    float4 color = 0;
    if (Mode == 20u) color = Volume(SkyRay(uv));
    else if (Mode == 21u) color = Scatter(SkyRay(uv));
    else if (Mode == 22u || Mode == 23u)
    {
        float2 q = uv - 0.5;
        float fade = 1 - smoothstep(0.11, 0.239, dot(q, q));
        float3 origin = LightPos + Span * (RightAxis * q.x + UpAxis * q.y);
        if (Mode == 22u) color = Shadow(origin, fade);
        else color = WaterCookie(origin, fade);
    }
    else if (Mode == 24u) color = Shafts(SkyRay(uv));
    uint4 rgba = (uint4)round(saturate(color) * 255);
    Pixels[id.y * Width + id.x] = rgba.r | (rgba.g << 8) | (rgba.b << 16) | (rgba.a << 24);
}
