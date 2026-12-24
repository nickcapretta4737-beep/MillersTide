// One 16^3 display-color lookup table. Unity's Texture3D expects red to
// vary fastest, then green, then blue. Each 256-wide row is one blue slice.
cbuffer Parameters : register(b0) {
    uint Width, Height, Mode, Quality;
    float4 Args[64];
};
RWStructuredBuffer<uint> Pixels : register(u0);

[numthreads(8,8,1)]
void Shade(uint3 id : SV_DispatchThreadID) {
    if (id.x >= Width || id.y >= Height) return;
    float3 rgb = float3(id.x & 15, id.x >> 4, id.y) / 15.0;
    float peak = max(rgb.r, max(rgb.g, rgb.b));
    float toe = 1 - smoothstep(0, .38, peak);
    float tone;
    if (Quality == 1) {
        // Natural. Steepen the midtones, open dark corners and soften glare.
        float shoulder = smoothstep(.62, 1, peak);
        tone = .50 * (peak - .5 + toe - shoulder);
    } else if (Quality == 2) {
        // Shadow detail. Lift dim surfaces without washing out lit panels.
        tone = .72 * (1 - smoothstep(.04, .78, peak));
    } else {
        // Vivid. Ease off the chroma boost near the gamut boundary so
        // saturated warning lamps and cable colors keep their detail.
        float headroom = min(1 - peak, min(rgb.r, min(rgb.g, rgb.b)));
        float luma = dot(rgb, float3(.2126, .7152, .0722));
        rgb += (rgb - luma) * (.14 * smoothstep(0, .24, headroom));
        tone = .52 * (peak - .5) + .22 * toe;
    }
    // Scale the channels together to retain hue and anchor black and white.
    rgb *= 1 + (1 - peak) * tone;
    uint3 c = (uint3)round(saturate(rgb) * 255);
    Pixels[id.y * Width + id.x] = c.r | (c.g << 8) | (c.b << 16) | 0xff000000u;
}
