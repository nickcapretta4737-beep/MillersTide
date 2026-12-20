// Texture coordinates and tint match TideOrbitalPlanet's linear RGBA overlay.
cbuffer Lighting : register(b0)
{
    float3 Sun;
    float Intensity;
    float3 View;
    uint Width;
    float3 Reflection;
    uint Height;
};
RWStructuredBuffer<uint> Pixels : register(u0);

[numthreads(8, 8, 1)]
void Shade(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= Width || id.y >= Height)
        return;

    float theta = 3.14159265 * (1.0 - (id.y + 0.5) / Height);
    float phi = 6.28318531 * (id.x + 0.5) / Width;
    float3 n = float3(sin(theta) * cos(phi), cos(theta), sin(theta) * sin(phi));
    float sunDot = dot(n, Sun);
    float sunlit = smoothstep(-0.16, 0.61, sunDot) * Intensity;
    float shadow = lerp(0.57, 0.035, sunlit);
    float limb = 1.0 - saturate(dot(n, View));
    float rim = 0.14 * limb * limb * limb;
    float glint = saturate(dot(n, Reflection));
    [unroll] for (int i = 0; i < 5; ++i)
        glint *= glint;
    float highlight = (0.26 + 0.74 * sunlit) * rim + 0.13 * sunlit * glint;
    float opacity = highlight + (1.0 - highlight) * shadow;
    float twilight = saturate((sunDot + 0.10) / 0.20)
        * (1.0 - saturate((sunDot - 0.10) / 0.21)) * Intensity;
    float3 light = lerp(float3(0.42, 0.66, 0.93), float3(0.83, 0.63, 0.46), twilight * 0.44);
    float3 tint = lerp(float3(0.048, 0.092, 0.163), light, highlight / opacity);
    uint4 rgba = (uint4)round(saturate(float4(tint, opacity)) * 255.0);
    Pixels[id.y * Width + id.x] = rgba.x | (rgba.y << 8) | (rgba.z << 16) | (rgba.w << 24);
}
